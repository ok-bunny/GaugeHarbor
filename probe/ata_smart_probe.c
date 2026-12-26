// smart_ata_probe.c — 通过 IOATASMARTInterface（内核 SAT 翻译）读 USB/SATA 机械盘 SMART
// 接口挂在带 "SMART Capable" 属性的服务上（USB 盘为 IOBlockStorageServices）
#include <stdio.h>
#include <string.h>
#include <CoreFoundation/CoreFoundation.h>
#include <IOKit/IOKitLib.h>
#include <IOKit/IOCFPlugIn.h>
#include <IOKit/storage/ata/ATASMARTLib.h>

#include "ata_report.h"
#include "probe_media.h"

static void report(const char *bsd, IOATASMARTInterface **ifc) {
    printf("\n===== %s =====\n", bsd);

    Boolean exceeded = false;
    IOReturn kr = (*ifc)->SMARTReturnStatus(ifc, &exceeded);
    enum ata_status status = kr == kIOReturnSuccess ? (exceeded ? ATA_FAILING : ATA_VERIFIED) : ATA_UNKNOWN;
    if (kr == kIOReturnSuccess)
        printf("  SMART 结论: %s\n", exceeded ? "Failing（阈值已超）" : "Verified（正常）");
    else
        printf("  SMARTReturnStatus: 0x%x\n", kr);

    unsigned char ident[512];
    UInt32 outSize = 0;
    memset(ident, 0, sizeof(ident));
    kr = (*ifc)->GetATAIdentifyData(ifc, ident, sizeof(ident), &outSize);
    if (kr == kIOReturnSuccess && outSize >= 94) {
        char model[41], serial[21], fw[9];
        memcpy(model, ident + 54, 40); model[40] = 0;
        memcpy(serial, ident + 20, 20); serial[20] = 0;
        memcpy(fw, ident + 46, 8); fw[8] = 0;
        for (int i = 0; i < 20; i++) { char t = model[i*2]; model[i*2] = model[i*2+1]; model[i*2+1] = t; }
        for (int i = 0; i < 10; i++) { char t = serial[i*2]; serial[i*2] = serial[i*2+1]; serial[i*2+1] = t; }
        for (int i = 0; i < 4; i++) { char t = fw[i*2]; fw[i*2] = fw[i*2+1]; fw[i*2+1] = t; }
        printf("  型号: %s\n  序列号: %s\n  固件: %s\n", model, serial, fw);
    } else {
        printf("  GetATAIdentifyData: 0x%x\n", kr);
    }

    ATASMARTData d;
    memset(&d, 0, sizeof(d));
    kr = (*ifc)->SMARTReadData(ifc, &d);
    if (kr != kIOReturnSuccess) {
        printf("  SMARTReadData: 0x%x\n", kr);
        report_attributes(NULL, NULL, status);
        return;
    }
    ATASMARTDataThresholds th = {0};
    int haveTh = (*ifc)->SMARTReadDataThresholds(ifc, &th) == kIOReturnSuccess;
    report_attributes((const uint8_t *)&d, haveTh ? (const uint8_t *)&th : NULL, status);
}

// 从整盘 IOMedia 向上找带 "SMART Capable" 的祖先
static io_object_t find_smart_capable(io_object_t media) {
    io_object_t cur = media;
    IOObjectRetain(cur);
    for (int up = 0; up < 12; up++) {
        CFTypeRef sc = IORegistryEntryCreateCFProperty(cur, CFSTR(kIOPropertySMARTCapableKey),
                                                       kCFAllocatorDefault, 0);
        if (sc) {
            int capable = CFEqual(sc, kCFBooleanTrue);
            CFRelease(sc);
            if (capable) return cur;
        }
        io_object_t parent = 0;
        if (IORegistryEntryGetParentEntry(cur, kIOServicePlane, &parent) != KERN_SUCCESS) break;
        IOObjectRelease(cur);
        cur = parent;
    }
    if (cur) IOObjectRelease(cur);
    return 0;
}

int main(void) {
    io_iterator_t iter = 0;
    if (IOServiceGetMatchingServices(kIOMainPortDefault, IOServiceMatching("IOMedia"),
                                     &iter) != KERN_SUCCESS) return 1;
    io_object_t media;
    int n = 0;
    while ((media = IOIteratorNext(iter)) != 0) {
        char bsd[32] = "";
        if (!whole_media_bsd(media, bsd, sizeof(bsd))) { IOObjectRelease(media); continue; }
        io_object_t svc = find_smart_capable(media);
        IOObjectRelease(media);
        if (!svc) continue;

        IOCFPlugInInterface **plugin = NULL;
        SInt32 score = 0;
        IOReturn kr = IOCreatePlugInInterfaceForService(svc, kIOATASMARTUserClientTypeID,
                                                        kIOCFPlugInInterfaceID, &plugin, &score);
        if (kr != KERN_SUCCESS || !plugin) {
            printf("\n===== %s =====\n  打开 ATA SMART 接口失败: 0x%x\n", bsd, kr);
            IOObjectRelease(svc);
            continue;
        }
        IOATASMARTInterface **ifc = NULL;
        if ((*plugin)->QueryInterface(plugin, CFUUIDGetUUIDBytes(kIOATASMARTInterfaceID),
                                      (LPVOID *)&ifc) != S_OK || !ifc) {
            IODestroyPlugInInterface(plugin);
            IOObjectRelease(svc);
            continue;
        }
        report(bsd, ifc);
        (*ifc)->Release(ifc);
        IODestroyPlugInInterface(plugin);
        IOObjectRelease(svc);
        n++;
    }
    IOObjectRelease(iter);
    if (n == 0) fprintf(stderr, "没有 SMART Capable 的 SATA/USB 磁盘\n");
    return 0;
}
