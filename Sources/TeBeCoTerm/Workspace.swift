import AppKit

@MainActor final class Workspace: NSWindowController, NSWindowDelegate {
    private(set) var tabs: [TerminalTab] = []
    private(set) var selected: TerminalTab?
    var onClose: (() -> Void)?
    private let host = NSView()
    private let strip = NSStackView()
    private let scroll = NSScrollView()
    private var dropdown: ActionButton!
    private var palette: Palette?
    private var tabLabels: [ObjectIdentifier: ActionButton] = [:]

    init() {
        let window = TerminalWindow(contentRect: NSRect(x: 0, y: 0, width: 934, height: 520), styleMask: [.titled,.closable,.resizable,.miniaturizable,.fullSizeContentView], backing: .buffered, defer: false)
        super.init(window: window)
        window.delegate = self; window.titleVisibility = .hidden; window.titlebarAppearsTransparent = true
        window.isMovableByWindowBackground = true; window.minSize = NSSize(width: 440, height: 260)
        window.isReleasedWhenClosed = false; window.appearance = NSAppearance(named: .darkAqua)
        window.tabbingMode = .disallowed; window.center()
        let content = NSView(); window.contentView = content
        let bar = NSVisualEffectView(); bar.material = .titlebar; bar.blendingMode = .withinWindow
        content.addSubview(bar); content.addSubview(host)
        for view in [bar, host] { view.translatesAutoresizingMaskIntoConstraints = false }
        NSLayoutConstraint.activate([bar.topAnchor.constraint(equalTo: content.topAnchor), bar.leadingAnchor.constraint(equalTo: content.leadingAnchor), bar.trailingAnchor.constraint(equalTo: content.trailingAnchor), bar.heightAnchor.constraint(equalToConstant: 40), host.topAnchor.constraint(equalTo: bar.bottomAnchor), host.leadingAnchor.constraint(equalTo: content.leadingAnchor), host.trailingAnchor.constraint(equalTo: content.trailingAnchor), host.bottomAnchor.constraint(equalTo: content.bottomAnchor)])
        strip.orientation = .horizontal; strip.spacing = 3; strip.alignment = .centerY
        scroll.drawsBackground = false; scroll.borderType = .noBorder; scroll.documentView = strip
        scroll.horizontalScrollElasticity = .none; scroll.hasHorizontalScroller = false
        bar.addSubview(scroll); scroll.translatesAutoresizingMaskIntoConstraints = false
        let plus = ActionButton(symbol: "plus", hint: "New tab (⌘T)") { [weak self] in self?.newTab() }
        dropdown = ActionButton(symbol: "chevron.down", hint: "Profiles and actions") { [weak self] in self?.profileMenu() }
        let buttons = NSStackView(views: [plus, dropdown]); buttons.spacing = 2
        for button in [plus, dropdown!] { button.widthAnchor.constraint(equalToConstant: 27).isActive = true; button.heightAnchor.constraint(equalToConstant: 28).isActive = true }
        bar.addSubview(buttons); buttons.translatesAutoresizingMaskIntoConstraints = false
        let preferredWidth = scroll.widthAnchor.constraint(equalTo: strip.widthAnchor); preferredWidth.priority = .defaultHigh
        NSLayoutConstraint.activate([scroll.leadingAnchor.constraint(equalTo: bar.leadingAnchor, constant: 82), scroll.centerYAnchor.constraint(equalTo: bar.centerYAnchor), scroll.heightAnchor.constraint(equalToConstant: 34), preferredWidth, buttons.leadingAnchor.constraint(equalTo: scroll.trailingAnchor, constant: 5), buttons.centerYAnchor.constraint(equalTo: bar.centerYAnchor), buttons.trailingAnchor.constraint(lessThanOrEqualTo: bar.trailingAnchor, constant: -12)])
    }
    required init?(coder: NSCoder) { fatalError("programmatic UI") }

    private func wire(_ pane: TerminalPane, to tab: TerminalTab) {
        pane.onFocus = { [weak self, weak tab, weak pane] in
            guard let self, let tab, let pane, self.selected === tab else { return }
            tab.active = pane; self.refreshTitle(tab); self.highlight(tab)
        }
        pane.onTitle = { [weak self, weak tab] in if let tab { self?.refreshTitle(tab) } }
        pane.onCleanExit = { [weak self, weak tab, weak pane] in if let tab, let pane { self?.close(pane, in: tab) } }
    }
    func newTab(_ profile: Profile? = nil) {
        let pane = TerminalPane(profile: profile ?? SettingsStore.shared.preferred)
        let tab = TerminalTab(pane); tabs.append(tab); wire(pane, to: tab); select(tab); pane.start()
    }
    func split(vertical: Bool) {
        guard let tab = selected else { return }
        let pane = TerminalPane(profile: tab.active.profile)
        wire(pane, to: tab); tab.split(with: pane, vertical: vertical); focus(); highlight(tab); pane.start()
    }
    private func highlight(_ tab: TerminalTab) {
        let panes = tab.panes
        for pane in panes {
            pane.layer?.borderWidth = panes.count > 1 && pane === tab.active ? 1 : 0
            pane.layer?.borderColor = NSColor.controlAccentColor.cgColor
        }
    }
    private func select(_ tab: TerminalTab) {
        selected?.root.removeFromSuperview(); selected = tab
        host.addSubview(tab.root); host.superview?.layoutSubtreeIfNeeded(); tab.root.frame = host.bounds
        rebuildStrip(); focus(); highlight(tab)
    }
    func focus() { window?.makeFirstResponder(selected?.active.terminal) }
    func cycleTab(_ delta: Int) {
        guard let selected, let i = tabs.firstIndex(where: { $0 === selected }) else { return }
        select(tabs[(i + tabs.count + delta) % tabs.count])
    }
    func cyclePane() {
        guard let tab = selected, let i = tab.panes.firstIndex(of: tab.active) else { return }
        tab.active = tab.panes[(i + 1) % tab.panes.count]; focus()
    }
    func closeActive() { if let tab = selected { close(tab.active, in: tab) } }
    private func close(_ pane: TerminalPane, in tab: TerminalTab) {
        if tab.panes.count == 1 { closeTab(tab); return }
        pane.stop(); tab.remove(pane)
        if tab === selected { focus(); highlight(tab) }; refreshTitle(tab)
    }
    private func closeTab(_ tab: TerminalTab) {
        guard let i = tabs.firstIndex(where: { $0 === tab }) else { return }
        for pane in tab.panes { pane.stop() }
        tabs.remove(at: i)
        if tabs.isEmpty { window?.close() }
        else if selected === tab { select(tabs[min(i, tabs.count-1)]) } else { rebuildStrip() }
    }
    func windowWillClose(_ notification: Notification) {
        for tab in tabs { for pane in tab.panes { pane.stop() } }
        tabs.removeAll(); selected = nil; onClose?()
    }
    func refreshSettings() { for tab in tabs { for pane in tab.panes { pane.applySettings() } } }

    private func refreshTitle(_ tab: TerminalTab) {
        let label = tabLabels[ObjectIdentifier(tab)]; label?.title = "  " + tab.active.title; label?.toolTip = tab.active.title
        if selected === tab { window?.title = "\(tab.active.title) — TeBeCoTerm" }
    }
    private func rebuildStrip() {
        tabLabels.removeAll()
        strip.arrangedSubviews.forEach { $0.removeFromSuperview() }
        var selectedChip: NSView?
        for tab in tabs {
            let pick = ActionButton(symbol: "terminal", hint: "Select \(tab.active.profile.name) tab") { [weak self, weak tab] in if let tab { self?.select(tab) } }
            let close = ActionButton(symbol: "xmark", hint: "Close tab") { [weak self, weak tab] in if let tab { self?.closeTab(tab) } }
            pick.imagePosition = .imageLeading; tabLabels[ObjectIdentifier(tab)] = pick; refreshTitle(tab)
            let chip = NSStackView(views: [pick, close]); chip.spacing = 4; chip.edgeInsets = NSEdgeInsets(top: 0, left: 10, bottom: 0, right: 6)
            chip.wantsLayer = true; chip.layer?.cornerRadius = 6
            chip.layer?.backgroundColor = NSColor.white.withAlphaComponent(selected === tab ? 0.14 : 0.035).cgColor
            close.widthAnchor.constraint(equalToConstant: 22).isActive = true
            chip.widthAnchor.constraint(equalToConstant: 156).isActive = true; chip.heightAnchor.constraint(equalToConstant: 30).isActive = true
            pick.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
            strip.addArrangedSubview(chip); if selected === tab { selectedChip = chip }
        }
        strip.setFrameSize(NSSize(width: tabs.count * 159 - min(3, tabs.count * 3), height: 34)); strip.layoutSubtreeIfNeeded()
        if let selectedChip { selectedChip.scrollToVisible(selectedChip.bounds) }
    }
    private func profileMenu() {
        let menu = NSMenu()
        for profile in SettingsStore.shared.value.profiles {
            menu.addAction(profile.name, symbol: "terminal") { [weak self] in self?.newTab(profile) }
        }
        menu.addItem(.separator()); menu.addAction("Command Palette…", symbol: "command") { [weak self] in self?.showPalette() }
        menu.addAction("Settings…", symbol: "gearshape") { [weak self] in self?.settings() }
        menu.popUp(positioning: nil, at: NSPoint(x: 0, y: -3), in: dropdown)
    }
    func settings() { if let window { SettingsPanel.show(in: window) } }
    func find() {
        let item = NSMenuItem(); item.tag = Int(NSFindPanelAction.showFindPanel.rawValue)
        selected?.active.terminal.performFindPanelAction(item)
    }
    func showPalette() {
        guard let window, window.attachedSheet == nil else { return }
        var actions: [Choice] = [
            .init("New tab", "⌘T", { [weak self] in self?.newTab() }),
            .init("Split pane right", "⌘D", { [weak self] in self?.split(vertical: true) }),
            .init("Split pane down", "⇧⌘D", { [weak self] in self?.split(vertical: false) }),
            .init("Focus next pane", "⌥⌘→", { [weak self] in self?.cyclePane() }),
            .init("Next tab", "⇧⌘]", { [weak self] in self?.cycleTab(1) }),
            .init("Find in terminal", "⌘F", { [weak self] in self?.find() }),
            .init("Settings…", "⌘,", { [weak self] in self?.settings() }),
            .init("Close pane", "⌘W", { [weak self] in self?.closeActive() })]
        for p in SettingsStore.shared.value.profiles { actions.append(.init("New tab: \(p.name)", "Profile", { [weak self] in self?.newTab(p) })) }
        let picker = Palette(actions); palette = picker
        window.beginSheet(picker.panel) { [weak self, weak picker] _ in
            let action = picker?.result; self?.palette = nil; self?.focus(); action?()
        }
        picker.panel.makeFirstResponder(picker.search)
    }
}

@MainActor private final class MenuAction: NSObject {
    let action: () -> Void
    init(_ action: @escaping () -> Void) { self.action = action }
    @objc func run() { action() }
}
extension NSMenu {
    @MainActor func addAction(_ title: String, symbol: String, action: @escaping () -> Void) {
        let target = MenuAction(action); let item = NSMenuItem(title: title, action: #selector(MenuAction.run), keyEquivalent: "")
        item.target = target; item.representedObject = target; item.image = NSImage(systemSymbolName: symbol, accessibilityDescription: nil); addItem(item)
    }
}
