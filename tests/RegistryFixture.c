#include "RegistryFixture.h"
#include <CoreFoundation/CoreFoundation.h>
#include <IOKit/IOKitLib.h>
#include <IOKit/IOCFPlugIn.h>
#include <IOKit/storage/ata/ATASMARTLib.h>
#include <IOKit/storage/nvme/NVMeSMARTLibExternal.h>
#include <string.h>

// The iterator yields physical disks followed by an image, a partition and a synthesized whole disk.
static int diskCount, cursor, valid, wholeReads, smartOpens;
enum { MEDIA = 1000, IMAGE_PARENT = 100000, NVME_PARENT, NESTED_MEDIA, NVME_DRIVER };
void set_fixture(int disks, int validIterator) {
    diskCount = disks;
    valid = validIterator;
    cursor = wholeReads = smartOpens = 0;
}
int fixture_whole_reads(void) { return wholeReads; }
int fixture_smart_opens(void) { return smartOpens; }

static kern_return_t matching(mach_port_t port, CFDictionaryRef match, io_iterator_t *it) {
    (void)port;
    CFRelease(match);
    *it = 1;
    return KERN_SUCCESS;
}
static io_object_t next(io_iterator_t it) {
    return it && cursor < diskCount + 3 ? MEDIA + ++cursor : 0;
}
static kern_return_t fixture_parent(io_registry_entry_t node, const char *plane, io_registry_entry_t *out) {
    (void)plane;
    if (node == MEDIA + 1) *out = NVME_DRIVER;
    else if (node == NVME_DRIVER) *out = NVME_PARENT;
    else if (node == (unsigned)(MEDIA + diskCount + 1)) *out = IMAGE_PARENT;
    else if (node == (unsigned)(MEDIA + diskCount + 3)) *out = NESTED_MEDIA;
    else return KERN_FAILURE;
    return KERN_SUCCESS;
}
static CFTypeRef property(io_registry_entry_t node, CFStringRef key, CFAllocatorRef allocator, IOOptionBits flags) {
    (void)allocator; (void)flags;
    if (node == NVME_PARENT && CFEqual(key, CFSTR(kIOPropertyNVMeSMARTCapableKey))) return CFRetain(kCFBooleanTrue);
    if (node == IMAGE_PARENT && CFEqual(key, CFSTR("Protocol Characteristics"))) {
        const void *keys[] = { CFSTR("Physical Interconnect") }, *values[] = { CFSTR("Virtual Interface") };
        return CFDictionaryCreate(NULL, keys, values, 1, &kCFTypeDictionaryKeyCallBacks, &kCFTypeDictionaryValueCallBacks);
    }
    if (node <= MEDIA || node >= IMAGE_PARENT) return NULL;
    unsigned number = node - MEDIA;
    if (CFEqual(key, CFSTR("Whole"))) {
        wholeReads++;
        return CFRetain(number == (unsigned)(diskCount + 2) ? kCFBooleanFalse : kCFBooleanTrue);
    }
    if (CFEqual(key, CFSTR("BSD Name"))) return CFStringCreateWithFormat(NULL, NULL, CFSTR("disk%u"), number);
    if (CFEqual(key, CFSTR("SMART Status"))) return CFRetain(number == 17 ? CFSTR("Failing") : CFSTR("Verified"));
    // Wrong-typed registry values exercise the release/skip path.
    if (CFEqual(key, CFSTR("Size")) || CFEqual(key, CFSTR("Device Characteristics")))
        return CFStringCreateWithCString(NULL, "unknown", kCFStringEncodingUTF8);
    return NULL;
}
static kern_return_t fixture_plugin(io_service_t s, CFUUIDRef a, CFUUIDRef b, IOCFPlugInInterface ***p, SInt32 *score) {
    (void)s; (void)a; (void)b; (void)p; (void)score;
    smartOpens++;
    return KERN_FAILURE;
}
#define IOServiceGetMatchingServices matching
#define IOIteratorNext next
#define IOIteratorIsValid(it) (valid)
#define IORegistryEntryGetParentEntry fixture_parent
#define IORegistryEntryCreateCFProperty property
#define IOObjectConformsTo(node, name) ((node) == NESTED_MEDIA && strcmp(name, "IOMedia") == 0)
#define IOCreatePlugInInterfaceForService fixture_plugin
#define IOObjectRetain(node) ((void)(node))
#define IOObjectRelease(node) ((void)(node))
#include "../app/Sources/smart_bridge.c"
