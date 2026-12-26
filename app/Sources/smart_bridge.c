// smart_bridge.c — 通过 IOKit 官方接口读取磁盘 SMART 数据（无需 root）
// 数据源 1: IONVMeSMARTInterface（NVMe SMART/Health 日志完整数值）
// 数据源 2: IOMedia 的 "SMART Status" 属性（SATA 盘兜底，Verified/Failing）
#include "smart_bridge.h"
#include "ata_attributes.h"

#include <errno.h>
#include <stdio.h>
#include <string.h>
#include <CoreFoundation/CoreFoundation.h>
#include <IOKit/IOKitLib.h>
#include <IOKit/IOCFPlugIn.h>
#include <IOKit/storage/nvme/NVMeSMARTLibExternal.h>
#include <IOKit/storage/ata/ATASMARTLib.h>
#include <IOKit/storage/IOStorageProtocolCharacteristics.h>

static void copy_str(char *dst, size_t cap, const uint8_t *src, size_t n) {
    size_t end = n < cap - 1 ? n : cap - 1;
    size_t start = 0;
    while (start < end && (src[start] == ' ' || src[start] == 0)) start++;
    while (end > start && (src[end - 1] == ' ' || src[end - 1] == 0)) end--;
    if (start == end) return;
    memcpy(dst, src + start, end - start);
    dst[end - start] = 0;
}

static void try_nvme_smart(dh_disk_info_t *d, io_object_t svc) {
    IOCFPlugInInterface **plugin = NULL;
    SInt32 score = 0;
    if (IOCreatePlugInInterfaceForService(svc, kIONVMeSMARTUserClientTypeID,
                                          kIOCFPlugInInterfaceID, &plugin,
                                          &score) == KERN_SUCCESS && plugin) {
        IONVMeSMARTInterface **ifc = NULL;
        if ((*plugin)->QueryInterface(plugin,
                CFUUIDGetUUIDBytes(kIONVMeSMARTInterfaceID),
                (LPVOID *)&ifc) == S_OK && ifc) {
            NVMeIdentifyControllerStruct ident;
            memset(&ident, 0, sizeof(ident));
            if ((*ifc)->GetIdentifyData(ifc, &ident, 0) == KERN_SUCCESS) {
                copy_str(d->model, sizeof(d->model), ident.MODEL_NUMBER,
                         kNVMeIdentifyControllerModelNumberLen);
                copy_str(d->serial, sizeof(d->serial), ident.SERIAL_NUMBER,
                         kNVMeIdentifyControllerSerialNumberLen);
                copy_str(d->firmware, sizeof(d->firmware), ident.FW_REVISION,
                         kNVMeIdentifyControllerFirmwareRevisionLen);
            }
            NVMeSMARTData s;
            memset(&s, 0, sizeof(s));
            if ((*ifc)->SMARTReadData(ifc, &s) == KERN_SUCCESS) {
                d->have_nvme_detail = 1;
                d->critical_warning = s.CRITICAL_WARNING;
                d->temperature_k = s.TEMPERATURE;
                d->spare = s.AVAILABLE_SPARE;
                d->spare_threshold = s.AVAILABLE_SPARE_THRESHOLD;
                d->percentage_used = s.PERCENTAGE_USED;
                d->data_units_read = s.DATA_UNITS_READ[0];
                d->data_units_written = s.DATA_UNITS_WRITTEN[0];
                d->host_read_cmds = s.HOST_READ_COMMANDS[0];
                d->host_write_cmds = s.HOST_WRITE_COMMANDS[0];
                d->busy_minutes = s.CONTROLLER_BUSY_TIME[0];
                d->power_cycles = s.POWER_CYCLES[0];
                d->power_on_hours = s.POWER_ON_HOURS[0];
                d->unsafe_shutdowns = s.UNSAFE_SHUTDOWNS[0];
                d->media_errors = s.MEDIA_ERRORS[0];
                d->error_log_entries = s.NUM_ERROR_INFO_LOG_ENTRIES[0];
            }
            (*ifc)->Release(ifc);
        }
        IODestroyPlugInInterface(plugin);
    }
}

static void ata_ident_str(char *dst, size_t cap, const uint8_t *src, size_t words) {
    // ATA 字符串按 16 位字字节交换
    uint8_t tmp[64];
    if (words * 2 > sizeof(tmp)) words = sizeof(tmp) / 2;
    memcpy(tmp, src, words * 2);
    for (size_t i = 0; i < words; i++) {
        uint8_t t = tmp[i * 2];
        tmp[i * 2] = tmp[i * 2 + 1];
        tmp[i * 2 + 1] = t;
    }
    copy_str(dst, cap, tmp, words * 2);
}

static void parse_ata_attributes(dh_disk_info_t *d, const ATASMARTData *sd) {
    if (!dh_ata_page_valid((const uint8_t *)sd)) return;

    int tempC = -1;
    for (int i = 0; i < 30; i++) {
        const uint8_t *a = sd->vendorSpecific1 + 2 + 12 * i;
        if (!a[0]) continue;
        uint64_t raw = dh_ata_raw(a);
        dh_ata_value_t value = { .raw = raw, .present = 1 };
        switch (a[0]) {
        case 5:   d->ata_realloc_sectors = value; break;
        case 9:   d->ata_power_on_hours = value; break;
        case 12:  d->ata_power_cycles = value; break;
        case 192: d->ata_unsafe_shutdowns = value; break;
        case 197: d->ata_pending_sectors = value; break;
        case 198: d->ata_offline_unc = value; break;
        case 199: d->ata_crc_errors = value; break;
        case 241: d->ata_lba_written = value; break;
        case 242: d->ata_lba_read = value; break;
        case 194: tempC = (int)(raw & 0xFF); break;
        case 190: if (tempC < 0) tempC = (int)(raw & 0xFF); break;
        default: continue;
        }
        d->have_ata_detail = 1;
    }
    if (tempC >= 0) d->temperature_k = (unsigned)(tempC + 273);
}

static void try_ata_smart(dh_disk_info_t *d, io_object_t svc) {
    IOCFPlugInInterface **plugin = NULL;
    SInt32 score = 0;
    IOReturn kr = IOCreatePlugInInterfaceForService(svc, kIOATASMARTUserClientTypeID,
                                                    kIOCFPlugInInterfaceID, &plugin, &score);
    if (kr != KERN_SUCCESS || !plugin) return;

    IOATASMARTInterface **ifc = NULL;
    if ((*plugin)->QueryInterface(plugin, CFUUIDGetUUIDBytes(kIOATASMARTInterfaceID),
                                  (LPVOID *)&ifc) != S_OK || !ifc) {
        IODestroyPlugInInterface(plugin);
        return;
    }

    // SMART 结论（Verified / Failing）
    Boolean exceeded = false;
    if ((*ifc)->SMARTReturnStatus(ifc, &exceeded) == kIOReturnSuccess)
        d->smart_status = exceeded ? DH_SMART_FAILING : DH_SMART_VERIFIED;

    // 型号 / 序列号 / 固件（identify 为权威来源）
    UInt8 ident[512];
    UInt32 outSize = 0;
    memset(ident, 0, sizeof(ident));
    if ((*ifc)->GetATAIdentifyData(ifc, ident, sizeof(ident), &outSize) == kIOReturnSuccess &&
        outSize >= 94) {
        ata_ident_str(d->model, sizeof(d->model), ident + 54, 20);
        ata_ident_str(d->serial, sizeof(d->serial), ident + 20, 10);
        ata_ident_str(d->firmware, sizeof(d->firmware), ident + 46, 4);
    }

    // SMART 属性表
    ATASMARTData sd;
    memset(&sd, 0, sizeof(sd));
    if ((*ifc)->SMARTReadData(ifc, &sd) == kIOReturnSuccess)
        parse_ata_attributes(d, &sd);

    (*ifc)->Release(ifc);
    IODestroyPlugInInterface(plugin);
}

static CFTypeRef copy_typed_property(io_registry_entry_t entry, CFStringRef key, CFTypeID type)
    CF_RETURNS_RETAINED;
static CFTypeRef copy_typed_property(io_registry_entry_t entry, CFStringRef key, CFTypeID type) {
    CFTypeRef value = IORegistryEntryCreateCFProperty(entry, key, kCFAllocatorDefault, 0);
    if (value && CFGetTypeID(value) != type) {
        CFRelease(value);
        return NULL;
    }
    return value;
}

static int has_flag(io_registry_entry_t entry, CFStringRef key) {
    CFBooleanRef flag = copy_typed_property(entry, key, CFBooleanGetTypeID());
    if (!flag) return 0;
    int enabled = CFBooleanGetValue(flag);
    CFRelease(flag);
    return enabled;
}

static void fill_string(char *dest, size_t size, CFTypeRef value) {
    if (!dest[0] && value && CFGetTypeID(value) == CFStringGetTypeID() &&
        !CFStringGetCString(value, dest, (CFIndex)size, kCFStringEncodingUTF8)) dest[0] = 0;
}

static void read_identity(dh_disk_info_t *d, CFDictionaryRef dict) {
    fill_string(d->serial, sizeof(d->serial), CFDictionaryGetValue(dict, CFSTR("Serial Number")));
    fill_string(d->firmware, sizeof(d->firmware), CFDictionaryGetValue(dict, CFSTR("Product Revision Level")));
    fill_string(d->model, sizeof(d->model), CFDictionaryGetValue(dict, CFSTR("Model")));
    if (!d->model[0]) {
        char vendor[64] = "", product[64] = "";
        fill_string(vendor, sizeof(vendor), CFDictionaryGetValue(dict, CFSTR("Vendor Name")));
        fill_string(product, sizeof(product), CFDictionaryGetValue(dict, CFSTR("Product Name")));
        snprintf(d->model, sizeof(d->model), "%s%s%s", vendor, vendor[0] && product[0] ? " " : "", product);
    }
}

static int read_media(io_registry_entry_t media, dh_disk_info_t *d) {
    if (!has_flag(media, CFSTR("Whole"))) return 0;
    CFStringRef name = copy_typed_property(media, CFSTR("BSD Name"), CFStringGetTypeID());
    if (name) {
        fill_string(d->bsd, sizeof(d->bsd), name);
        CFRelease(name);
    }

    CFTypeRef status = copy_typed_property(media, CFSTR("SMART Status"), CFStringGetTypeID());
    if (status) {
        if (CFEqual(status, CFSTR("Verified"))) d->smart_status = DH_SMART_VERIFIED;
        else if (CFEqual(status, CFSTR("Failing"))) d->smart_status = DH_SMART_FAILING;
        CFRelease(status);
    }
    CFNumberRef size = copy_typed_property(media, CFSTR("Size"), CFNumberGetTypeID());
    if (size) {
        int64_t bytes = 0;
        if (CFNumberGetValue(size, kCFNumberSInt64Type, &bytes) && bytes > 0) d->size_bytes = bytes;
        CFRelease(size);
    }
    d->is_internal = has_flag(media, CFSTR("Internal"));

    // 从唯一的整盘沿提供者链取标识和 SMART 服务。控制器本身不产生磁盘条目。
    io_object_t entry = media, nvme = 0, ata = 0;
    int physical = 1;
    IOObjectRetain(entry);
    while (entry) {
        if ((entry != media && IOObjectConformsTo(entry, "IOMedia")) ||
            IOObjectConformsTo(entry, "IOHDIXHDDrive") || IOObjectConformsTo(entry, "AppleRAIDSet") ||
            has_flag(entry, CFSTR("Virtual"))) physical = 0;
        CFDictionaryRef protocol = copy_typed_property(entry, CFSTR("Protocol Characteristics"), CFDictionaryGetTypeID());
        if (protocol) {
            CFTypeRef bus = CFDictionaryGetValue(protocol, CFSTR(kIOPropertyPhysicalInterconnectTypeKey));
            CFTypeRef location = CFDictionaryGetValue(protocol, CFSTR(kIOPropertyPhysicalInterconnectLocationKey));
            if ((bus && (CFEqual(bus, CFSTR(kIOPropertyPhysicalInterconnectTypeVirtual)) ||
                         CFEqual(bus, CFSTR("Disk Image")))) ||
                (location && CFEqual(location, CFSTR(kIOPropertyInterconnectFileKey)))) physical = 0;
            fill_string(d->transport, sizeof(d->transport), bus);
            if (location && CFEqual(location, CFSTR(kIOPropertyInternalKey))) d->is_internal = 1;
            CFRelease(protocol);
        }
        if (!physical) { IOObjectRelease(entry); break; }

        CFDictionaryRef chars = copy_typed_property(entry, CFSTR("Device Characteristics"), CFDictionaryGetTypeID());
        if (chars) { read_identity(d, chars); CFRelease(chars); }
        if (!nvme && has_flag(entry, CFSTR(kIOPropertyNVMeSMARTCapableKey))) {
            IOObjectRetain(entry);
            nvme = entry;
        }
        if (!ata && has_flag(entry, CFSTR(kIOPropertySMARTCapableKey))) {
            IOObjectRetain(entry);
            ata = entry;
        }
        io_object_t parent = 0;
        kern_return_t kr = IORegistryEntryGetParentEntry(entry, kIOServicePlane, &parent);
        IOObjectRelease(entry);
        entry = kr == KERN_SUCCESS ? parent : 0;
    }
    if (physical && d->bsd[0]) {
        if (strcmp(d->transport, kIOPropertyPhysicalInterconnectTypeAppleFabric) == 0) d->is_internal = 1;
        if (nvme) try_nvme_smart(d, nvme);
        if (!d->have_nvme_detail && ata) try_ata_smart(d, ata);
    }
    if (nvme) IOObjectRelease(nvme);
    if (ata) IOObjectRelease(ata);
    if (!physical) return 0;
    return d->bsd[0] ? 1 : -1;
}

int dh_enumerate_disks(dh_disk_visitor_t visit, void *context) {
    io_iterator_t iter = 0;
    if (!visit || IOServiceGetMatchingServices(kIOMainPortDefault, IOServiceMatching("IOMedia"), &iter)
                  != KERN_SUCCESS) return 0;
    int complete = 1;
    io_object_t media;
    while ((media = IOIteratorNext(iter))) {
        dh_disk_info_t disk = {0};
        int state = read_media(media, &disk);
        if (state > 0) visit(&disk, context);
        if (state < 0) complete = 0;
        IOObjectRelease(media);
    }
    if (!IOIteratorIsValid(iter)) complete = 0;
    IOObjectRelease(iter);
    return complete;
}

struct disk_buffer {
    dh_disk_info_t *out;
    int capacity, count, overflow;
};

static void copy_disk(const dh_disk_info_t *disk, void *context) {
    struct disk_buffer *buffer = context;
    if (buffer->count == buffer->capacity) buffer->overflow = 1;
    else buffer->out[buffer->count++] = *disk;
}

int dh_probe_disks(dh_disk_info_t *out, int capacity) {
    if (!out || capacity <= 0) return -EINVAL;
    struct disk_buffer buffer = { .out = out, .capacity = capacity };
    if (!dh_enumerate_disks(copy_disk, &buffer)) return -EIO;
    return buffer.overflow ? -ENOSPC : buffer.count;
}
