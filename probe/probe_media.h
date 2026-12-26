#ifndef GH_PROBE_MEDIA_H
#define GH_PROBE_MEDIA_H

#include <CoreFoundation/CoreFoundation.h>
#include <IOKit/IOKitLib.h>

// A SMART service can serve several disks. Read the name from the whole medium being reported.
static int whole_media_bsd(io_object_t media, char *out, size_t cap) {
    if (!IOObjectConformsTo(media, "IOMedia")) return 0;
    CFTypeRef whole = IORegistryEntryCreateCFProperty(media, CFSTR("Whole"), kCFAllocatorDefault, 0);
    if (!whole) return 0;
    int eligible = CFEqual(whole, kCFBooleanTrue);
    CFRelease(whole);
    if (!eligible) return 0;
    CFTypeRef uuid = IORegistryEntryCreateCFProperty(media, CFSTR("UUID"), kCFAllocatorDefault, 0);
    if (uuid) { CFRelease(uuid); return 0; }
    CFTypeRef name = IORegistryEntryCreateCFProperty(media, CFSTR("BSD Name"), kCFAllocatorDefault, 0);
    if (!name) return 0;
    int found = CFGetTypeID(name) == CFStringGetTypeID() &&
                CFStringGetCString(name, out, (CFIndex)cap, kCFStringEncodingUTF8) && out[0];
    CFRelease(name);
    return found;
}
#endif
