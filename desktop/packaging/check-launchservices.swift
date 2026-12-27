// On a disposable Mac runner, open the .app via Launch Services as Finder does.
// This checks a local build, not a browser download's quarantine assessment.
import AppKit

guard ProcessInfo.processInfo.environment["GITHUB_ACTIONS"] == "true",
      CommandLine.arguments.count == 2 else { exit(2) }
let bundle = URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true).resolvingSymlinksInPath()
let trace = FileManager.default.homeDirectoryForCurrentUser
    .appendingPathComponent("Library/Logs/JimmCL/startup.log")
let previous = try? String(contentsOf: trace, encoding: .utf8)
let configuration = NSWorkspace.OpenConfiguration()
configuration.createsNewApplicationInstance = true
NSWorkspace.shared.openApplication(at: bundle, configuration: configuration) { app, error in
    guard let app, app.bundleURL?.resolvingSymlinksInPath().path == bundle.path else {
        print("Launch Services could not open the expected JimmCL bundle: \(String(describing: error))")
        exit(1)
    }
    DispatchQueue.main.asyncAfter(deadline: .now() + 12) {
        let current = try? String(contentsOf: trace, encoding: .utf8)
        let ready = current != previous && current?.components(separatedBy: .newlines).contains("first-frame") == true
        let alive = !app.isTerminated && app.isFinishedLaunching
        print("Launch Services: fresh main window frame = \(ready), still running = \(alive)")
        if !app.isTerminated { _ = app.forceTerminate() }
        exit(ready && alive ? 0 : 1)
    }
}
DispatchQueue.main.asyncAfter(deadline: .now() + 60) {
    print("Launch Services did not respond in time")
    exit(1)
}
RunLoop.main.run()
