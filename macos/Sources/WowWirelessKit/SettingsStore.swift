import Foundation

public final class SettingsStore {
    private struct Document: Codable {
        var schemaVersion: Int
        var settings: MouseSettings
    }

    private let fileURL: URL

    public init() {
        let base = FileManager.default.urls(
            for: .applicationSupportDirectory, in: .userDomainMask
        ).first ?? URL(fileURLWithPath: NSHomeDirectory())
            .appendingPathComponent("Library/Application Support")
        let directory = base.appendingPathComponent(
            "WoWWirelessStudio", isDirectory: true)
        fileURL = directory.appendingPathComponent("settings.json")
    }

    public func load() -> MouseSettings {
        guard let data = try? Data(contentsOf: fileURL),
              let document = try? JSONDecoder().decode(Document.self, from: data),
              document.schemaVersion == 1
        else {
            return MouseSettings()
        }
        return document.settings
    }

    public func save(_ settings: MouseSettings) {
        let directory = fileURL.deletingLastPathComponent()
        try? FileManager.default.createDirectory(
            at: directory, withIntermediateDirectories: true)
        let document = Document(schemaVersion: 1, settings: settings)
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        guard let data = try? encoder.encode(document) else {
            return
        }
        try? data.write(to: fileURL, options: .atomic)
    }
}
