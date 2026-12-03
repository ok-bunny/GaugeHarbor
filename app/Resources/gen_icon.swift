// swiftc -parse-as-library gen_icon.swift -o gen_icon; ./gen_icon GaugeHarbor.png GaugeHarbor.iconset
import Foundation
import ImageIO
import UniformTypeIdentifiers

@main
struct GenerateIcons {
    static func main() throws {
        guard CommandLine.arguments.count == 3 else {
            throw NSError(domain: "GaugeHarbor.Icon", code: 1,
                          userInfo: [NSLocalizedDescriptionKey: "Usage: gen_icon <master.png> <output.iconset>"])
        }
        let input = URL(fileURLWithPath: CommandLine.arguments[1])
        let out = URL(fileURLWithPath: CommandLine.arguments[2], isDirectory: true)
        guard let source = CGImageSourceCreateWithURL(input as CFURL, nil) else {
            throw CocoaError(.fileReadCorruptFile)
        }
        try FileManager.default.createDirectory(at: out, withIntermediateDirectories: true)
        for points in [16, 32, 128, 256, 512] {
            for scale in [1, 2] {
                let pixels = points * scale
                let name = "icon_\(points)x\(points)\(scale == 2 ? "@2x" : "").png"
                let options: [CFString: Any] = [
                    kCGImageSourceCreateThumbnailFromImageAlways: true,
                    kCGImageSourceThumbnailMaxPixelSize: pixels
                ]
                guard let image = CGImageSourceCreateThumbnailAtIndex(source, 0, options as CFDictionary),
                      let file = CGImageDestinationCreateWithURL(out.appendingPathComponent(name) as CFURL,
                                                                UTType.png.identifier as CFString, 1, nil)
                else { throw CocoaError(.fileWriteUnknown) }
                CGImageDestinationAddImage(file, image, nil)
                guard CGImageDestinationFinalize(file) else { throw CocoaError(.fileWriteUnknown) }
            }
        }
    }
}
