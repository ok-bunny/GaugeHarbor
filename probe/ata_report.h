#ifndef GH_ATA_REPORT_H
#define GH_ATA_REPORT_H

#include <stdio.h>
#include <inttypes.h>
#include "../app/Sources/ata_attributes.h"

enum ata_status { ATA_UNKNOWN, ATA_VERIFIED, ATA_FAILING };

static const char *attr_name(unsigned id) {
    switch (id) {
    case 1: return "Raw 读取错误率";
    case 3: return "主轴起旋时间";
    case 4: return "启停次数";
    case 5: return "重映射扇区数";
    case 7: return "寻道错误率";
    case 9: return "通电小时数";
    case 10: return "主轴重试次数";
    case 11: return "校准重试次数";
    case 12: return "通电周期数";
    case 170: return "保留块磨损";
    case 173: return "磨损均衡次数";
    case 174: return "意外断电次数";
    case 175: return "断电保护失败";
    case 187: return "无法纠正的错误";
    case 190: return "气流温度";
    case 194: return "温度";
    case 196: return "重映射事件数";
    case 197: return "当前待映射扇区";
    case 198: return "离线无法纠正扇区";
    case 199: return "UDMA CRC 错误";
    case 200: return "多区错误率";
    case 240: return "磁头飞行时间";
    case 241: return "累计写入原始计数";
    case 242: return "累计读取原始计数";
    default: return "-";
    }
}

// 阈值表按属性 ID 匹配。第二个字节为阈值，缺失和数值 0 有不同含义。
static int threshold_for(const uint8_t *thresholds, unsigned id) {
    if (thresholds) {
        for (int i = 0; i < 30; i++) {
            const uint8_t *entry = thresholds + 2 + 12 * i;
            if (entry[0] == id) return entry[1];
        }
    }
    return -1;
}

static void report_attributes(const uint8_t *data, const uint8_t *thresholds, enum ata_status status) {
    int present = 0, sectorWarning = 0, tempC = -1;
    if (!dh_ata_page_valid(thresholds)) thresholds = NULL;
    if (dh_ata_page_valid(data)) {
        puts("  --- SMART 属性表（ID/名称/值/最差/原始值/阈值） ---");
        for (int i = 0; i < 30; i++) {
            const uint8_t *a = data + 2 + 12 * i;
            unsigned id = a[0];
            if (!id) continue;
            uint64_t raw = dh_ata_raw(a);
            int threshold = threshold_for(thresholds, id);
            printf("  %-4u %-20s %4u %4u %14" PRIu64 "  ", id, attr_name(id), a[3], a[4], raw);
            if (threshold >= 0) printf("%d\n", threshold); else puts("—");
            if (id == 194 || (id == 190 && tempC < 0)) tempC = (int)(raw & 0xff);
            if (id == 5 || id == 197 || id == 198) {
                present |= id == 5 ? 1 : id == 197 ? 2 : 4;
                if (raw) {
                    printf("  %s：%s（%" PRIu64 "）\n", id == 5 ? "警告" : "危险", attr_name(id), raw);
                    sectorWarning = 1;
                }
            }
        }
    } else {
        puts("  SMART 属性表不可用或校验失败");
    }
    if (tempC >= 0) printf("  温度: %d °C\n", tempC);
    if (status == ATA_FAILING) puts("  危险：设备自报 SMART 阈值超限");
    else if (!sectorWarning) {
        if (status == ATA_VERIFIED) puts("  健康：设备报告 SMART 阈值正常");
        else if (present == 7) puts("  关键扇区计数均为零，设备总体状态未知");
        else puts("  未知：设备总体状态或关键属性不可用");
    }
}

#endif
