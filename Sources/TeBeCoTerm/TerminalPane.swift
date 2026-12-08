import AppKit
import SwiftTerm

final class TerminalWindow: NSWindow {
    override func makeFirstResponder(_ responder: NSResponder?) -> Bool {
        let accepted = super.makeFirstResponder(responder)
        if accepted {
            var view = responder as? NSView
            while let current = view {
                if let pane = current as? TerminalPane { pane.onFocus?(); break }
                view = current.superview
            }
        }
        return accepted
    }
}

/// One terminal view and one PTY for the lifetime of a leaf, including while its tab is hidden.
final class TerminalPane: NSView, LocalProcessTerminalViewDelegate {
    let profile: Profile
    let terminal: LocalProcessTerminalView
    private(set) var title: String
    var onFocus: (() -> Void)?
    var onTitle: (() -> Void)?
    var onCleanExit: (() -> Void)?
    private var stopped = false
    private var launched = false

    init(profile: Profile) {
        self.profile = profile
        title = profile.name
        let rect = NSRect(x: 0, y: 0, width: 800, height: 440)
        terminal = LocalProcessTerminalView(frame: rect.insetBy(dx: 8, dy: 8))
        super.init(frame: rect)
        wantsLayer = true
        autoresizingMask = [.width, .height]
        terminal.autoresizingMask = [.width, .height]
        terminal.processDelegate = self
        addSubview(terminal)
        terminal.changeScrollback(9001)
        terminal.setCursorStyle(.blinkBar)
        applySettings()
    }
    required init?(coder: NSCoder) { fatalError("programmatic UI") }

    func applySettings() {
        let store = SettingsStore.shared
        let scheme = store.scheme(for: profile)
        layer?.backgroundColor = scheme.background.cgColor
        terminal.font = NSFont(name: "Cascadia Mono", size: CGFloat(store.value.fontSize)) ?? .monospacedSystemFont(ofSize: CGFloat(store.value.fontSize), weight: .regular)
        terminal.installColors(scheme.palette)
        terminal.nativeForegroundColor = scheme.foreground
        terminal.nativeBackgroundColor = scheme.background
        terminal.caretColor = scheme.cursor
        terminal.selectedTextBackgroundColor = scheme.selection.withAlphaComponent(0.45)
        do { try terminal.setUseMetal(store.value.preferMetal) }
        catch { NSLog("Metal unavailable: %@; using Core Graphics", error.localizedDescription); try? terminal.setUseMetal(false) }
    }

    func start() {
        guard !launched, !stopped else { return }; launched = true
        var env = ProcessInfo.processInfo.environment
        env["TERM"] = "xterm-256color"
        env["COLORTERM"] = "truecolor"
        env["TERM_PROGRAM"] = "TeBeCoTerm"
        // Pass a POSIX argv directly. Profile text is never evaluated by a command shell.
        terminal.startProcess(executable: profile.executable, args: profile.arguments, environment: env.map { "\($0.key)=\($0.value)" }, currentDirectory: profile.directory)
    }
    func stop() {
        guard !stopped else { return }; stopped = true
        terminal.processDelegate = nil
        if launched { terminal.terminate() }
        releaseRenderer()
    }
    private func releaseRenderer() {
        // A Metal command buffer may still reference this view's textures.
        guard !terminal.updateUiClosed() else { return }
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.05) { self.releaseRenderer() }
    }
    func sizeChanged(source: LocalProcessTerminalView, newCols: Int, newRows: Int) {}
    func hostCurrentDirectoryUpdate(source: TerminalView, directory: String?) {}
    func setTerminalTitle(source: LocalProcessTerminalView, title: String) {
        let clean = title.components(separatedBy: .controlCharacters).joined()
        self.title = clean.isEmpty ? profile.name : String(clean.prefix(120)); onTitle?()
    }
    func processTerminated(source: TerminalView, exitCode: Int32?) {
        guard !stopped else { return }
        if exitCode == 0 { onCleanExit?() }
        else { ended(exitCode.map { "Exit status \($0)" } ?? "Process ended") }
    }
    func processFailedToStart(source: TerminalView, error: LocalProcessError) { ended("Launch failed: \(error)") }
    private func ended(_ message: String) {
        title = "\(profile.name) — exited"; onTitle?()
        terminal.feed(text: "\r\n[\(message). Press ⌘W to close this pane.]\r\n")
    }
}

/// Keep the split views themselves rather than reconstructing them on tab switches;
/// divider positions, scrollback, focus and child processes then survive switching.
@MainActor final class TerminalTab {
    private(set) var root: NSView
    var active: TerminalPane
    init(_ pane: TerminalPane) { root = pane; active = pane }

    var panes: [TerminalPane] {
        func leaves(_ view: NSView) -> [TerminalPane] {
            if let leaf = view as? TerminalPane { return [leaf] }
            return (view as? NSSplitView)?.arrangedSubviews.flatMap(leaves) ?? []
        }
        return leaves(root)
    }
    func split(with next: TerminalPane, vertical: Bool) {
        let old = active
        let split = NSSplitView(frame: old.frame)
        split.dividerStyle = .thin; split.isVertical = vertical
        split.autoresizingMask = [.width, .height]
        replace(old, by: split)
        split.addArrangedSubview(old); split.addArrangedSubview(next)
        split.adjustSubviews()
        split.setPosition((vertical ? split.bounds.width : split.bounds.height) / 2, ofDividerAt: 0)
        active = next
    }
    func remove(_ leaf: TerminalPane) {
        guard let parent = leaf.superview as? NSSplitView,
              let other = parent.arrangedSubviews.first(where: { $0 !== leaf }) else { return }
        leaf.removeFromSuperview(); other.removeFromSuperview()
        replace(parent, by: other)
        // Closing a nested split should focus its surviving sibling, not an unrelated pane.
        if active === leaf {
            var neighbor = other
            while let branch = neighbor as? NSSplitView, let first = branch.arrangedSubviews.first { neighbor = first }
            if let pane = neighbor as? TerminalPane { active = pane }
        }
    }
    private func replace(_ old: NSView, by new: NSView) {
        new.frame = old.frame
        if old === root {
            // NSSplitView disables mask translation for arranged subviews; the tab host sizes its root by frame.
            new.translatesAutoresizingMaskIntoConstraints = true
            root = new
        }
        if let parent = old.superview as? NSSplitView, let index = parent.arrangedSubviews.firstIndex(of: old) {
            old.removeFromSuperview(); parent.insertArrangedSubview(new, at: index)
        } else { old.superview?.replaceSubview(old, with: new) }
    }
}
