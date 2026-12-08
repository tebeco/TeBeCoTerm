import AppKit
import XCTest
@testable import TeBeCoTerm

final class AppTests: XCTestCase {
    @MainActor func testReleaseSchemesAndProfiles() throws {
        let schemes = try Scheme.bundled()
        XCTAssertEqual(schemes.count, 16); XCTAssertTrue(schemes.allSatisfy { $0.palette.count == 16 })
        let campbell = try XCTUnwrap(schemes.first { $0.name == "Campbell" })
        XCTAssertEqual(campbell.palette[1].red, 0xC5C5); XCTAssertEqual(campbell.palette[1].green, 0x0F0F)
        try Settings.initial.validate(schemes: schemes.map(\.name))
    }
    @MainActor func testReloadIsAtomicAndDoesNotOverwriteInvalidJSON() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: dir) }
        let store = SettingsStore(url: dir.appendingPathComponent("settings.json")); try store.load()
        var edited = store.value; edited.colorScheme = "Solarized Light"; edited.preferMetal = false
        try store.save(edited); try store.load(); XCTAssertEqual(store.value, edited)
        var invalid = edited; invalid.profiles.append(edited.profiles[0]); XCTAssertThrowsError(try store.save(invalid))
        invalid = edited; invalid.profiles[0].executable = "/does/not/exist"; XCTAssertThrowsError(try store.save(invalid))
        let broken = Data("not json".utf8); try broken.write(to: store.url)
        XCTAssertThrowsError(try store.load()); XCTAssertEqual(store.value, edited); XCTAssertEqual(try Data(contentsOf: store.url), broken)
    }
    @MainActor private func waitUntil(_ predicate: () -> Bool) async -> Bool {
        for _ in 0..<150 { if predicate() { return true }; try? await Task.sleep(for: .milliseconds(30)) }; return predicate()
    }
    @MainActor func testInteractivePTYAndFailureStatus() async throws {
        _ = NSApplication.shared
        let script = "test -t 0 && test -t 1 || exit 3; read -r line; printf '\\033]2;PTY title\\007\\033[32mreceived:%s:%s\\033[0m\\n' \"$line\" \"$TERM\"; exit 7"
        let pane = TerminalPane(profile: Profile(name: "Test", executable: "/bin/sh", arguments: ["-c", script], startingDirectory: "/tmp")); defer { pane.stop() }
        var titles: [String] = []; pane.onTitle = { titles.append(pane.title) }; defer { pane.onTitle = nil }
        pane.start(); pane.terminal.process.send(data: Array("hello\n".utf8)[...])
        let ended = await waitUntil { pane.title == "Test — exited" }; XCTAssertTrue(ended)
        let text = String(decoding: pane.terminal.getBufferAsData(), as: UTF8.self)
        XCTAssertTrue(text.contains("received:hello:xterm-256color")); XCTAssertTrue(text.contains("Exit status 7")); XCTAssertTrue(titles.contains("PTY title"))
    }
    @MainActor func testTabsRetainSessionsAndNestedPanesCollapse() async throws {
        _ = NSApplication.shared
        let workspace = Workspace(); defer { workspace.window?.close() }
        // No user's shell startup files are read in this test.
        let cat = Profile(name: "cat", executable: "/bin/cat", arguments: [], startingDirectory: "/tmp")
        workspace.newTab(cat); let first = try XCTUnwrap(workspace.selected); let original = first.active
        let pid = original.terminal.process.shellPid; XCTAssertGreaterThan(pid, 0)
        workspace.split(vertical: true); workspace.split(vertical: false); XCTAssertEqual(first.panes.count, 3)
        workspace.newTab(cat); workspace.cycleTab(-1); XCTAssertTrue(workspace.selected === first)
        workspace.closeActive(); workspace.closeActive(); XCTAssertTrue(first.root === original); XCTAssertTrue(first.active === original)
        XCTAssertEqual(original.terminal.process.shellPid, pid); XCTAssertTrue(original.terminal.process.running)
        workspace.newTab(Profile(name: "exit", executable: "/usr/bin/true", arguments: [], startingDirectory: "/tmp"))
        let closed = await waitUntil { workspace.tabs.count == 2 }; XCTAssertTrue(closed)
        workspace.window?.close(); let stopped = await waitUntil { !original.terminal.process.running }; XCTAssertTrue(stopped)
    }
    @MainActor func testClosingSplitRestoresSurvivingTerminalViewport() async throws {
        _ = NSApplication.shared
        let script = #"while read -r line; do [ "$line" = exit ] && exit 0; echo "reply:$line"; done"#
        let shell = Profile(name: "shell", executable: "/bin/sh", arguments: ["-c", script], startingDirectory: "/tmp")
        for vertical in [true, false] {
            let workspace = Workspace(); defer { workspace.window?.close() }
            let window = try XCTUnwrap(workspace.window); window.orderBack(nil)
            workspace.newTab(shell)
            let tab = try XCTUnwrap(workspace.selected), original = tab.active
            let pid = original.terminal.process.shellPid
            func viewport(_ pane: TerminalPane) -> NSRect {
                // The assigned frame can look right until AppKit lays out the promoted view.
                window.contentView?.layoutSubtreeIfNeeded()
                return pane.terminal.convert(pane.terminal.visibleRect, to: nil)
            }
            func typeLine(_ text: String) throws {
                let input = try XCTUnwrap(window.firstResponder as? NSTextInputClient)
                input.insertText(text + "\r", replacementRange: NSRange(location: NSNotFound, length: 0))
            }
            func output() -> String { String(decoding: original.terminal.getBufferAsData(), as: UTF8.self) }
            let full = viewport(original)
            XCTAssertGreaterThan(full.width, 0); XCTAssertGreaterThan(full.height, 0)
            try typeLine("before")
            let wroteBefore = await waitUntil { output().contains("reply:before") }; XCTAssertTrue(wroteBefore)

            workspace.split(vertical: vertical)
            let sibling = tab.active, half = viewport(sibling)
            workspace.split(vertical: !vertical)
            workspace.closeActive()
            XCTAssertTrue(window.firstResponder === sibling.terminal)
            XCTAssertEqual(viewport(sibling), half)

            if vertical {
                try typeLine("exit")
                let closed = await waitUntil { tab.panes.count == 1 }; XCTAssertTrue(closed)
            } else { workspace.closeActive() }
            XCTAssertTrue(window.firstResponder === original.terminal)
            XCTAssertEqual(viewport(original), full)
            XCTAssertEqual(original.terminal.process.shellPid, pid)
            try typeLine("after")
            let wroteAfter = await waitUntil { output().contains("reply:after") }; XCTAssertTrue(wroteAfter)
            XCTAssertTrue(output().contains("reply:before"))
        }
    }
    @MainActor func testResizingUpdatesPTYAndPaletteRunsSelectedAction() async throws {
        _ = NSApplication.shared
        let workspace = Workspace(); defer { workspace.window?.close() }
        let window = try XCTUnwrap(workspace.window); window.orderBack(nil)
        // Observe what the child sees, not just the view's bounds.
        let profile = Profile(name: "size", executable: "/bin/sh", arguments: ["-c", "while read -r line; do printf 'size:'; stty size; done"], startingDirectory: "/tmp")
        workspace.newTab(profile)
        let pane = try XCTUnwrap(workspace.selected?.active)
        window.setContentSize(NSSize(width: 720, height: 420)); window.contentView?.layoutSubtreeIfNeeded()
        let dims = pane.terminal.terminalDimensions; XCTAssertGreaterThan(dims.cols, 40); XCTAssertGreaterThan(dims.rows, 10)
        pane.terminal.process.send(data: Array("size\n".utf8)[...]); let expected = "size:\(dims.rows) \(dims.cols)"
        let resized = await waitUntil { String(decoding: pane.terminal.getBufferAsData(), as: UTF8.self).contains(expected) }; XCTAssertTrue(resized)
        workspace.showPalette()
        let sheet = try XCTUnwrap(window.attachedSheet)
        func searchField(_ view: NSView) -> NSSearchField? {
            (view as? NSSearchField) ?? view.subviews.lazy.compactMap(searchField).first
        }
        let search = try XCTUnwrap(searchField(try XCTUnwrap(sheet.contentView)))
        search.stringValue = "split pane right"
        let picker = try XCTUnwrap(search.delegate as? Palette)
        picker.controlTextDidChange(Notification(name: NSControl.textDidChangeNotification))
        XCTAssertTrue(picker.control(search, textView: NSTextView(), doCommandBy: #selector(NSResponder.insertNewline(_:))))
        let split = await waitUntil { workspace.selected?.panes.count == 2 }; XCTAssertTrue(split)
    }
}
