// swift-tools-version: 6.2
import PackageDescription

let package = Package(
    name: "TeBeCoTerm",
    platforms: [.macOS(.v14)],
    dependencies: [
        .package(
            url: "https://github.com/migueldeicaza/SwiftTerm.git",
            exact: "1.99.5"
        ),
    ],
    targets: [
        .executableTarget(name: "TeBeCoTerm", dependencies: ["SwiftTerm"], resources: [.process("Resources")]),
        .testTarget(name: "TeBeCoTermTests", dependencies: ["TeBeCoTerm"])
    ]
)
