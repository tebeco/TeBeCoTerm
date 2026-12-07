import AppKit
import SwiftTerm

struct Profile: Codable, Equatable {
    var name: String
    var executable: String
    var arguments: [String]
    var startingDirectory: String
    var colorScheme: String?

    var directory: String { (startingDirectory as NSString).expandingTildeInPath }
}

struct Settings: Codable, Equatable {
    var profiles: [Profile]
    var defaultProfile: String
    var colorScheme = "Campbell"
    var fontSize = 12
    var preferMetal = true

    static var initial: Self {
        let shell = getpwuid(getuid()).flatMap { $0.pointee.pw_shell.map { String(cString: $0) } } ?? "/bin/zsh"
        var profiles: [Profile] = []
        for path in [shell, "/bin/zsh", "/bin/bash"] where FileManager.default.isExecutableFile(atPath: path) {
            let name = URL(fileURLWithPath: path).lastPathComponent
            if !profiles.contains(where: { $0.name == name }) {
                profiles.append(Profile(name: name, executable: path, arguments: ["-l"], startingDirectory: "~"))
            }
        }
        return Settings(profiles: profiles, defaultProfile: profiles[0].name)
    }

    func validate(schemes: [String]) throws {
        func invalid(_ reason: String) -> NSError {
            NSError(domain: "TeBeCoTerm.Settings", code: 1, userInfo: [NSLocalizedDescriptionKey: reason])
        }
        guard profiles.contains(where: { $0.name == defaultProfile }), Set(profiles.map(\.name)).count == profiles.count else {
            throw invalid("Profile names must be unique and the default profile must exist.")
        }
        guard (8...36).contains(fontSize), schemes.contains(colorScheme) else { throw invalid("Invalid color scheme or font size (8–36).") }
        for p in profiles {
            var isDirectory: ObjCBool = false
            guard !p.name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
                  p.executable.hasPrefix("/"), FileManager.default.fileExists(atPath: p.executable, isDirectory: &isDirectory), !isDirectory.boolValue,
                  FileManager.default.isExecutableFile(atPath: p.executable), p.directory.hasPrefix("/"),
                  FileManager.default.fileExists(atPath: p.directory, isDirectory: &isDirectory), isDirectory.boolValue,
                  p.colorScheme.map(schemes.contains) ?? true else { throw invalid("Check the name, executable, starting directory and color scheme for profile ‘\(p.name)’. ") }
        }
    }
}

struct Scheme {
    let name: String
    let foreground, background, cursor, selection: NSColor
    let palette: [SwiftTerm.Color]

    static func bundled() throws -> [Scheme] {
        let url = Bundle.main.url(forResource: "schemes", withExtension: "json") ?? Bundle.module.url(forResource: "schemes", withExtension: "json")!
        let rows = try JSONDecoder().decode([[String: String]].self, from: Data(contentsOf: url))
        let keys = ["black", "red", "green", "yellow", "blue", "purple", "cyan", "white"]
        return rows.map { row in
            func rgb(_ key: String) -> (UInt8, UInt8, UInt8) {
                let hex = UInt32((row[key] ?? "#FFFFFF").dropFirst(), radix: 16)!
                return (UInt8(hex >> 16), UInt8(truncatingIfNeeded: hex >> 8), UInt8(truncatingIfNeeded: hex))
            }
            func color(_ key: String) -> NSColor {
                let (r,g,b) = rgb(key)
                return NSColor(srgbRed: CGFloat(r)/255, green: CGFloat(g)/255, blue: CGFloat(b)/255, alpha: 1)
            }
            return Scheme(name: row["name"]!, foreground: color("foreground"), background: color("background"), cursor: color("cursorColor"), selection: color("selectionBackground"), palette: (keys + keys.map { "bright" + $0.capitalized }).map {
                let (r,g,b) = rgb($0)
                return SwiftTerm.Color(red: UInt16(r)*257, green: UInt16(g)*257, blue: UInt16(b)*257)
            })
        }
    }
}

@MainActor final class SettingsStore {
    static let shared = SettingsStore()
    let schemes = try! Scheme.bundled() // build-time resources, not user input
    private(set) var value = Settings.initial
    let url: URL

    init(url: URL? = nil) {
        self.url = url ?? FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("TeBeCoTerm/settings.json")
    }

    func load() throws {
        if !FileManager.default.fileExists(atPath: url.path) { try save(value); return }
        let candidate = try JSONDecoder().decode(Settings.self, from: Data(contentsOf: url))
        try candidate.validate(schemes: schemes.map(\.name))
        value = candidate
    }

    func save(_ candidate: Settings) throws {
        try candidate.validate(schemes: schemes.map(\.name))
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]
        try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        try encoder.encode(candidate).write(to: url, options: .atomic)
        value = candidate
    }

    var preferred: Profile { value.profiles.first { $0.name == value.defaultProfile }! }
    func scheme(for profile: Profile) -> Scheme {
        schemes.first { $0.name == (profile.colorScheme ?? value.colorScheme) } ?? schemes.first { $0.name == value.colorScheme }!
    }
}
