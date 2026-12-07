import AppKit

final class ActionButton: NSButton {
    var invoke: (() -> Void)?
    init(_ title: String = "", symbol: String? = nil, hint: String, action: @escaping () -> Void) {
        super.init(frame: .zero)
        self.title = title; invoke = action; target = self; self.action = #selector(press)
        if let symbol { image = NSImage(systemSymbolName: symbol, accessibilityDescription: hint); imagePosition = title.isEmpty ? .imageOnly : .imageLeading }
        isBordered = false; bezelStyle = .inline; toolTip = hint; setAccessibilityLabel(hint)
        focusRingType = .none; refusesFirstResponder = true
        font = .systemFont(ofSize: 13, weight: .medium); lineBreakMode = .byTruncatingTail
    }
    @objc private func press() { invoke?() }
    required init?(coder: NSCoder) { fatalError("programmatic UI") }
}

@MainActor func pin(_ view: NSView, to parent: NSView, inset: CGFloat = 0) {
    view.translatesAutoresizingMaskIntoConstraints = false
    NSLayoutConstraint.activate([view.leadingAnchor.constraint(equalTo: parent.leadingAnchor, constant: inset), view.trailingAnchor.constraint(equalTo: parent.trailingAnchor, constant: -inset), view.topAnchor.constraint(equalTo: parent.topAnchor, constant: inset), view.bottomAnchor.constraint(equalTo: parent.bottomAnchor, constant: -inset)])
}

@MainActor func showError(_ error: Error, in window: NSWindow?) {
    let alert = NSAlert(error: error)
    if let window { alert.beginSheetModal(for: window) } else { alert.runModal() }
}
