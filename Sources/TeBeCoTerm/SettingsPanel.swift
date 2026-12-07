import AppKit

@MainActor enum SettingsPanel {
    static func show(in window: NSWindow) {
        guard window.attachedSheet == nil else { return }
        let store = SettingsStore.shared, alert = NSAlert()
        alert.messageText = "Settings"; alert.informativeText = "Choose defaults for this Mac. Edit profiles and shell arguments in settings.json."
        let profiles = NSPopUpButton(), schemes = NSPopUpButton()
        profiles.addItems(withTitles: store.value.profiles.map(\.name)); profiles.selectItem(withTitle: store.value.defaultProfile)
        schemes.addItems(withTitles: store.schemes.map(\.name)); schemes.selectItem(withTitle: store.value.colorScheme)
        let sizes = NSPopUpButton(); sizes.addItems(withTitles: (8...36).map(String.init)); sizes.selectItem(withTitle: String(store.value.fontSize))
        let metal = NSButton(checkboxWithTitle: "Prefer Metal (GPU)", target: nil, action: nil); metal.state = store.value.preferMetal ? .on : .off
        func label(_ name: String) -> NSTextField { .init(labelWithString: name) }
        let grid = NSGridView(views: [[label("Default profile"), profiles], [label("Color scheme"), schemes], [label("Font size (pt)"), sizes], [label("Renderer"), metal]])
        grid.rowSpacing = 8; grid.columnSpacing = 20; grid.frame.size = grid.fittingSize; alert.accessoryView = grid
        alert.addButton(withTitle: "Save"); alert.addButton(withTitle: "Cancel"); alert.addButton(withTitle: "Edit JSON…"); alert.addButton(withTitle: "Reload JSON")
        alert.beginSheetModal(for: window) { response in
            do {
                switch response.rawValue {
                case NSApplication.ModalResponse.alertFirstButtonReturn.rawValue:
                    var next = store.value; next.defaultProfile = profiles.titleOfSelectedItem!; next.colorScheme = schemes.titleOfSelectedItem!; next.fontSize = Int(sizes.titleOfSelectedItem!)!; next.preferMetal = metal.state == .on
                    try store.save(next)
                case NSApplication.ModalResponse.alertThirdButtonReturn.rawValue:
                    // Open as text even if a browser owns the .json extension.
                    if let editor = NSWorkspace.shared.urlForApplication(withBundleIdentifier: "com.apple.TextEdit") {
                        NSWorkspace.shared.open([store.url], withApplicationAt: editor, configuration: NSWorkspace.OpenConfiguration(), completionHandler: nil)
                    } else { NSWorkspace.shared.activateFileViewerSelecting([store.url]) }; return
                case NSApplication.ModalResponse.alertThirdButtonReturn.rawValue + 1: try store.load()
                default: return
                }
                for win in NSApp.windows { (win.windowController as? Workspace)?.refreshSettings() }
            } catch { showError(error, in: window) }
        }
    }
}
