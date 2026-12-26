// sat_probe.c — 通过 SCSITaskUserClient + SAT ATA PASS-THROUGH(16) 读取 USB 桥接 SATA 盘的 SMART
// 通常需要 root 权限（SCSI 任务透传在 macOS 上默认拒绝非特权进程）
#include "ata_report.h"
#include "probe_media.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <CoreFoundation/CoreFoundation.h>
#include <IOKit/IOKitLib.h>
#include <IOKit/IOCFPlugIn.h>
#include <IOKit/scsi/SCSITaskLib.h>
#include <IOKit/scsi/SCSICmds_REQUEST_SENSE_Defs.h>

// SAT ATA PASS-THROUGH(16)：PIO Data-In 读 512 字节
static int sat_read16(SCSITaskDeviceInterface **dev, UInt8 command, UInt8 features,
                      UInt8 lba_low, UInt8 lba_mid, UInt8 lba_high,
                      unsigned char *buf) {
    SCSITaskInterface **task = (*dev)->CreateSCSITask(dev);
    if (!task) { fprintf(stderr, "  CreateSCSITask 失败\n"); return -1; }

    UInt8 cdb[16];
    memset(cdb, 0, sizeof(cdb));
    cdb[0] = 0x85;                     // ATA PASS-THROUGH(16)
    cdb[1] = (4 << 1);                 // PROTOCOL=4 (PIO Data-In), EXTEND=0
    cdb[2] = (1 << 3) | (1 << 2) | 2;  // T_DIR=1(from device) BYTE_BLOK=1 T_LENGTH=2(sector count)
    cdb[4] = features;                 // FEATURES (7:0)
    cdb[6] = 1;                        // SECTOR_COUNT (7:0)
    cdb[8] = lba_low;                  // LBA_LOW (7:0)
    cdb[10] = lba_mid;                 // LBA_MID (7:0)
    cdb[12] = lba_high;                // LBA_HIGH (7:0)
    cdb[13] = 0xA0;                    // DEVICE (LBA 位)
    cdb[14] = command;                 // ATA COMMAND

    (*task)->SetTaskAttribute(task, kSCSITask_SIMPLE);
    (*task)->SetCommandDescriptorBlock(task, cdb, 16);
    SCSITaskSGElement sg;
    sg.address = (IOVirtualAddress)(uintptr_t)buf;
    sg.length = 512;
    (*task)->SetScatterGatherEntries(task, &sg, 1, 512, kSCSIDataTransfer_FromTargetToInitiator);
    (*task)->SetTimeoutDuration(task, 20000);

    SCSI_Sense_Data sense;
    memset(&sense, 0, sizeof(sense));
    SCSITaskStatus status = kSCSITaskStatus_GOOD;
    UInt64 realized = 0;
    IOReturn kr = (*task)->ExecuteTaskSync(task, &sense, &status, &realized);
    int rc = -1;
    if (kr != kIOReturnSuccess) {
        fprintf(stderr, "  ExecuteTaskSync: 0x%x（权限/系统错误）\n", kr);
    } else if (status == kSCSITaskStatus_CHECK_CONDITION) {
        fprintf(stderr, "  CHECK_CONDITION: key=%u ASC=0x%02x ASCQ=0x%02x\n",
                sense.SENSE_KEY & 0x0F, sense.ADDITIONAL_SENSE_CODE, sense.ADDITIONAL_SENSE_CODE_QUALIFIER);
    } else if (status != kSCSITaskStatus_GOOD) {
        fprintf(stderr, "  SCSI 状态 0x%x\n", status);
    } else if (realized < 512) {
        fprintf(stderr, "  传输不完整: %llu 字节\n", (unsigned long long)realized);
    } else {
        rc = 0;
    }
    (*task)->Release(task);
    return rc;
}

static void word_swap_str(unsigned char *s, int words) {
    for (int i = 0; i < words; i++) {
        unsigned char t = s[i * 2];
        s[i * 2] = s[i * 2 + 1];
        s[i * 2 + 1] = t;
    }
}

static void report_disk(SCSITaskDeviceInterface **dev, const char *bsd) {
    printf("\n===== %s =====\n", bsd);

    unsigned char buf[512] = {0};

    // IDENTIFY DEVICE
    if (sat_read16(dev, 0xEC, 0, 0, 0, 0, buf) == 0) {
        unsigned char model[41], serial[21], fw[9];
        memcpy(model, buf + 54, 40); model[40] = 0; word_swap_str(model, 20);
        memcpy(serial, buf + 20, 20); serial[20] = 0; word_swap_str(serial, 10);
        memcpy(fw, buf + 46, 8); fw[8] = 0; word_swap_str(fw, 4);
        printf("  型号: %s\n  序列号: %s\n  固件: %s\n", model, serial, fw);
    } else {
        printf("  IDENTIFY 失败\n");
    }

    // SMART READ DATA
    if (sat_read16(dev, 0xB0, 0xD0, 0, 0x4F, 0xC2, buf) == 0) {
        report_attributes(buf, NULL, ATA_UNKNOWN);
    } else {
        printf("  SMART READ DATA 失败\n");
    }
}

// 从整盘 IOMedia 沿父链向上找 IOSCSIPeripheralDeviceType00（SCSI 任务接口挂在那里）
static io_object_t find_pdt0(io_object_t media) {
    io_object_t cur = media;
    IOObjectRetain(cur);
    for (int up = 0; up < 12; up++) {
        char cls[128] = "";
        IOObjectGetClass(cur, cls);
        if (strcmp(cls, "IOSCSIPeripheralDeviceType00") == 0) return cur;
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
    kern_return_t kr = IOServiceGetMatchingServices(kIOMainPortDefault,
                                                    IOServiceMatching("IOMedia"),
                                                    &iter);
    if (kr != KERN_SUCCESS) { fprintf(stderr, "枚举 IOMedia 失败\n"); return 1; }

    io_object_t media;
    int n = 0;
    while ((media = IOIteratorNext(iter)) != 0) {
        char bsd[32] = "";
        if (!whole_media_bsd(media, bsd, sizeof(bsd))) { IOObjectRelease(media); continue; }

        io_object_t svc = find_pdt0(media);
        IOObjectRelease(media);
        if (!svc) continue;

        IOCFPlugInInterface **plugin = NULL;
        SInt32 score = 0;
        kr = IOCreatePlugInInterfaceForService(svc, kIOSCSITaskLibFactoryID,
                                               kIOCFPlugInInterfaceID, &plugin, &score);
        if (kr != KERN_SUCCESS || !plugin) {
            printf("\n===== %s =====\n  打开 SCSI 任务接口失败: 0x%x（很可能需要 root）\n", bsd, kr);
            IOObjectRelease(svc);
            continue;
        }
        SCSITaskDeviceInterface **dev = NULL;
        HRESULT qr = (*plugin)->QueryInterface(plugin,
                CFUUIDGetUUIDBytes(kIOSCSITaskDeviceInterfaceID), (LPVOID *)&dev);
        if (qr != S_OK || !dev) {
            printf("\n===== %s =====\n  QueryInterface 失败: %ld\n", bsd, (long)qr);
            IODestroyPlugInInterface(plugin);
            IOObjectRelease(svc);
            continue;
        }
        (*dev)->ObtainExclusiveAccess(dev);  // 拿不到也继续（只读查询）
        report_disk(dev, bsd);
        (*dev)->ReleaseExclusiveAccess(dev);
        (*dev)->Release(dev);
        IODestroyPlugInInterface(plugin);
        IOObjectRelease(svc);
        n++;
    }
    IOObjectRelease(iter);
    if (n == 0) fprintf(stderr, "没有可探测的 SCSI/USB 磁盘\n");
    return 0;
}
