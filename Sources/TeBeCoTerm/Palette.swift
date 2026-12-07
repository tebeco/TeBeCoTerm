import AppKit

@MainActor struct Choice {
    let title: String, hint: String
    let action: () -> Void
    init(_ title: String, _ hint: String, _ action: @escaping () -> Void) { self.title = title; self.hint = hint; self.action = action }
}

@MainActor final class Palette: NSObject, NSTableViewDataSource, NSTableViewDelegate, NSSearchFieldDelegate {
    let panel = NSPanel(contentRect: NSRect(x: 0, y: 0, width: 510, height: 330), styleMask: [.titled], backing: .buffered, defer: false)
    let search = NSSearchField()
    private let table = NSTableView()
    private let choices: [Choice]
    private var filtered: [Choice]
    private(set) var result: (() -> Void)?
    init(_ choices: [Choice]) {
        self.choices = choices; filtered = choices; super.init()
        panel.title = "Command Palette"; panel.appearance = NSAppearance(named: .darkAqua)
        search.placeholderString = "Search actions and profiles"; search.delegate = self; search.controlSize = .large
        let scroll = NSScrollView(); scroll.documentView = table; scroll.hasVerticalScroller = true
        table.headerView = nil; table.rowHeight = 28; table.delegate = self; table.dataSource = self; table.style = .fullWidth
        let col = NSTableColumn(identifier: .init("action")); table.addTableColumn(col); table.columnAutoresizingStyle = .lastColumnOnlyAutoresizingStyle
        table.target = self; table.doubleAction = #selector(choose)
        let caption = NSTextField(labelWithString: "↑ ↓  Navigate      ↩  Run      esc  Dismiss"); caption.textColor = .secondaryLabelColor; caption.font = .systemFont(ofSize: 11)
        let stack = NSStackView(views: [search, scroll, caption]); stack.orientation = .vertical; stack.alignment = .leading; stack.spacing = 10
        let root = NSView(); panel.contentView = root; root.addSubview(stack); pin(stack, to: root, inset: 14)
        for view in [search, scroll] as [NSView] { view.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true }
        select(0)
    }
    func numberOfRows(in tableView: NSTableView) -> Int { filtered.count }
    func tableView(_ tableView: NSTableView, viewFor tableColumn: NSTableColumn?, row: Int) -> NSView? {
        let item = filtered[row], title = NSTextField(labelWithString: item.title), hint = NSTextField(labelWithString: item.hint)
        hint.textColor = .secondaryLabelColor; hint.font = .monospacedSystemFont(ofSize: 11, weight: .regular)
        let stack = NSStackView(views: [title, NSView(), hint]); stack.edgeInsets = NSEdgeInsets(top: 0, left: 8, bottom: 0, right: 8); return stack
    }
    func controlTextDidChange(_ obj: Notification) {
        let query = search.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
        filtered = choices.filter { query.isEmpty || $0.title.localizedCaseInsensitiveContains(query) }
        table.reloadData(); select(0)
    }
    func control(_ control: NSControl, textView: NSTextView, doCommandBy selector: Selector) -> Bool {
        switch selector {
        case #selector(NSResponder.moveDown(_:)): select(table.selectedRow+1)
        case #selector(NSResponder.moveUp(_:)): select(table.selectedRow-1)
        case #selector(NSResponder.insertNewline(_:)): choose()
        case #selector(NSResponder.cancelOperation(_:)): panel.sheetParent?.endSheet(panel)
        default: return false
        }; return true
    }
    private func select(_ index: Int) {
        guard !filtered.isEmpty else { return }; let i = min(max(0,index),filtered.count-1)
        table.selectRowIndexes(IndexSet(integer: i), byExtendingSelection: false); table.scrollRowToVisible(i)
    }
    @objc private func choose() {
        guard filtered.indices.contains(table.selectedRow) else { return }; result = filtered[table.selectedRow].action; panel.sheetParent?.endSheet(panel)
    }
}
