#ifndef DH_ATA_ATTRIBUTES_H
#define DH_ATA_ATTRIBUTES_H

#include <stdint.h>

// ATA SMART 属性与阈值页均由 512 字节组成，包括校验字节。
static inline int dh_ata_page_valid(const uint8_t *page) {
    if (!page || (page[0] == 0 && page[1] == 0) || (page[0] == 0xff && page[1] == 0xff)) return 0;
    uint8_t sum = 0;
    for (int i = 0; i < 512; i++) sum += page[i];
    return sum == 0;
}

static inline uint64_t dh_ata_raw(const uint8_t *attribute) {
    uint64_t raw = 0;
    for (int i = 5; i >= 0; i--) raw = (raw << 8) | attribute[5 + i];
    return raw;
}

#endif
