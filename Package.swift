// swift-tools-version:5.9
import PackageDescription

let package = Package(
    name: "WoWWirelessStudio",
    platforms: [
        .macOS(.v13)
    ],
    products: [
        .executable(name: "WoWWirelessStudio", targets: ["WoWWirelessStudioApp"])
    ],
    targets: [
        .target(
            name: "CWowWirelessCore",
            path: "core",
            exclude: ["tests", "CMakeLists.txt"],
            publicHeadersPath: "include"
        ),
        .target(
            name: "CWowWirelessDarwin",
            dependencies: ["CWowWirelessCore"],
            path: "macos/Sources/CWowWirelessDarwin",
            publicHeadersPath: "include",
            linkerSettings: [
                .linkedFramework("IOKit"),
                .linkedFramework("CoreFoundation")
            ]
        ),
        .target(
            name: "WowWirelessKit",
            dependencies: ["CWowWirelessCore", "CWowWirelessDarwin"],
            path: "macos/Sources/WowWirelessKit"
        ),
        .executableTarget(
            name: "WoWWirelessStudioApp",
            dependencies: ["WowWirelessKit"],
            path: "macos/Sources/WoWWirelessStudioApp"
        ),
        .testTarget(
            name: "WowWirelessKitTests",
            dependencies: ["WowWirelessKit"],
            path: "macos/Tests/WowWirelessKitTests"
        )
    ]
)
