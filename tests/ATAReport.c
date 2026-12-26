#include "../probe/ata_report.h"
#include <assert.h>
#include <string.h>

static void checksum(uint8_t *page) {
    page[511] = 0;
    for (int i = 0; i < 511; i++) page[511] -= page[i];
}

int main(int argc, char **argv) {
    assert(argc == 2);
    uint8_t data[512] = {1}, thresholds[512] = {1};
    uint8_t *entry = data + 2, *threshold = thresholds + 2 + 12;
    entry[0] = threshold[0] = 5;
    threshold[1] = 42;
    checksum(thresholds);
    assert(threshold_for(thresholds, 5) == 42 && threshold_for(thresholds, 197) < 0);
    if (strcmp(argv[1], "pending") == 0) {
        entry[0] = 197;
        entry[5] = 1;
    }
    checksum(data);
    if (!strcmp(argv[1], "bad-checksum")) data[511]++;
    report_attributes(data, thresholds, !strcmp(argv[1], "failing") ? ATA_FAILING : ATA_UNKNOWN);
    return 0;
}
