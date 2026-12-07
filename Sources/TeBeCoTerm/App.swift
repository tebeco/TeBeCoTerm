import AppKit

@main
@MainActor enum TeBeCoTerm {
    static func main() {
        let app = NSApplication.shared, delegate = AppDelegate()
        app.setActivationPolicy(.regular); app.delegate = delegate
        withExtendedLifetime(delegate) { app.run() }
    }
}

@MainActor final class AppDelegate: NSObject, NSApplicationDelegate {
    private var workspaces: [Workspace] = []
    private var front: Workspace? { NSApp.keyWindow?.windowController as? Workspace }
    func applicationDidFinishLaunching(_ notification: Notification) {
        var settingsError: Error?
        do { try SettingsStore.shared.load() } catch { settingsError = error }
        installMenus(); newWindow(); NSApp.activate(ignoringOtherApps: true)
        if let settingsError { showError(settingsError, in: front?.window) }
    }
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool { if !flag { newWindow() }; return true }
    func applicationWillTerminate(_ notification: Notification) { for workspace in Array(workspaces) { workspace.window?.close() } }
    @objc func newWindow() {
        let workspace = Workspace(); workspaces.append(workspace)
        workspace.onClose = { [weak self, weak workspace] in self?.workspaces.removeAll { $0 === workspace } }
        if let previous = workspaces.dropLast().last?.window { workspace.window?.cascadeTopLeft(from: NSPoint(x: previous.frame.minX + 20, y: previous.frame.maxY - 20)) }
        workspace.showWindow(nil); workspace.newTab()
    }
    @objc func newTab() { if let front { front.newTab() } else if NSApp.keyWindow == nil { newWindow() } }
    @objc func closePane() { front?.closeActive() }
    @objc func splitRight() { front?.split(vertical: true) }
    @objc func splitDown() { front?.split(vertical: false) }
    @objc func nextPane() { front?.cyclePane() }
    @objc func nextTab() { front?.cycleTab(1) }
    @objc func previousTab() { front?.cycleTab(-1) }
    @objc func find() { front?.find() }
    @objc func settings() { front?.settings() }
    @objc func palette() { front?.showPalette() }

    private func installMenus() {
        let bar = NSMenu()
        func menu(_ name: String) -> NSMenu {
            let item = NSMenuItem(); bar.addItem(item); let menu = NSMenu(title: name); item.submenu = menu; return menu
        }
        func item(_ menu: NSMenu, _ name: String, _ action: Selector, _ key: String = "", _ modifiers: NSEvent.ModifierFlags = .command, _ target: AnyObject? = nil) {
            let i = menu.addItem(withTitle: name, action: action, keyEquivalent: key); i.target = target; i.keyEquivalentModifierMask = modifiers
        }
        let app = menu("TeBeCoTerm")
        item(app,"About TeBeCoTerm",#selector(NSApplication.orderFrontStandardAboutPanel(_:))); item(app,"Settings…",#selector(settings),",",.command,self)
        app.addItem(.separator()); item(app,"Hide TeBeCoTerm",#selector(NSApplication.hide(_:)),"h"); item(app,"Quit TeBeCoTerm",#selector(NSApplication.terminate(_:)),"q")
        let file = menu("Shell"); item(file,"New Tab",#selector(newTab),"t",.command,self); item(file,"New Window",#selector(newWindow),"n",.command,self)
        file.addItem(.separator()); item(file,"Split Pane Right",#selector(splitRight),"d",.command,self); item(file,"Split Pane Down",#selector(splitDown),"d",[.shift,.command],self)
        file.addItem(.separator()); item(file,"Close Pane",#selector(closePane),"w",.command,self); item(file,"Close Window",#selector(NSWindow.performClose(_:)),"w",[.shift,.command])
        let edit = menu("Edit"); item(edit,"Cut",#selector(NSText.cut(_:)),"x"); item(edit,"Copy",#selector(NSText.copy(_:)),"c"); item(edit,"Paste",#selector(NSText.paste(_:)),"v"); item(edit,"Select All",#selector(NSText.selectAll(_:)),"a"); edit.addItem(.separator()); item(edit,"Find…",#selector(find),"f",.command,self)
        let view = menu("View"); item(view,"Command Palette…",#selector(palette),"p",[.shift,.command],self); item(view,"Next Pane",#selector(nextPane),String(UnicodeScalar(NSRightArrowFunctionKey)!),[.option,.command],self)
        item(view,"Next Tab",#selector(nextTab),"]",[.command,.shift],self); item(view,"Previous Tab",#selector(previousTab),"[",[.command,.shift],self); item(view,"Enter Full Screen",#selector(NSWindow.toggleFullScreen(_:)),"f",[.control,.command])
        let window = menu("Window"); item(window,"Minimize",#selector(NSWindow.performMiniaturize(_:)),"m"); item(window,"Zoom",#selector(NSWindow.performZoom(_:))); NSApp.windowsMenu = window
        NSApp.mainMenu = bar
    }
}
