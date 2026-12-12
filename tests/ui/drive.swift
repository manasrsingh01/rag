// Drives the web interface in Safari's engine, in a window that is never shown.
// Usage: swift drive.swift <sign-in URL> <width>x<height> <light|dark> < steps
// Animations are off, because macOS pauses them in a hidden window.
// Steps, one per line:  js <code>   wait <condition> [; up to 90 s]   shot <file.png>   go <path>   sleep <seconds>
import AppKit
import WebKit

let args = CommandLine.arguments, size = args[2].split(separator: "x").map { Double($0)! }
let app = NSApplication.shared
app.setActivationPolicy(.prohibited)
let config = WKWebViewConfiguration()
config.websiteDataStore = .nonPersistent()
let log = WKUserScript(source: "addEventListener('DOMContentLoaded',()=>{const s=new CSSStyleSheet();s.replaceSync('*,*::before{animation:none!important;transition:none!important}');document.adoptedStyleSheets=[s]});window.__errors=[];addEventListener('error',e=>__errors.push(e.message||e.target.src||'load'),true);addEventListener('unhandledrejection',e=>__errors.push(String(e.reason)));addEventListener('securitypolicyviolation',e=>__errors.push('CSP '+e.violatedDirective+' '+e.blockedURI));", injectionTime: .atDocumentStart, forMainFrameOnly: true)
config.userContentController.addUserScript(log)
let view = WKWebView(frame: .init(x: 0, y: 0, width: size[0], height: size[1]), configuration: config)
let window = NSWindow(contentRect: view.frame, styleMask: [.borderless], backing: .buffered, defer: false)
window.contentView = view
window.appearance = NSAppearance(named: args[3] == "dark" ? .darkAqua : .aqua)

@MainActor func js(_ code: String) async -> Any? {
    do { return try await view.callAsyncJavaScript(code, arguments: [:], in: nil, contentWorld: .page) } catch { return "FAILED \(error.localizedDescription)" }
}
@MainActor func wait(_ condition: String) async -> Bool {
    for _ in 0..<900 {
        if await js("return !!(\(condition))") as? Bool == true { return true }
        try? await Task.sleep(for: .milliseconds(100))
    }
    return false
}

Task { @MainActor in
    var failed = false
    view.load(URLRequest(url: URL(string: args[1])!))
    while let line = readLine() {
        let parts = line.split(separator: " ", maxSplits: 1).map(String.init)
        guard parts.count == 2 else { continue }
        switch parts[0] {
        case "go": view.load(URLRequest(url: URL(string: "http://127.0.0.1:5210" + parts[1])!)); try? await Task.sleep(for: .milliseconds(400))
        case "sleep": try? await Task.sleep(for: .seconds(Double(parts[1])!))
        case "wait": if !(await wait(parts[1])) { print("TIMEOUT \(parts[1])"); failed = true }
        case "js": if let value = await js(parts[1]), !(value is NSNull) { print(value) }
        case "shot":
            try? await Task.sleep(for: .milliseconds(350))
            if let image = try? await view.takeSnapshot(configuration: nil), let tiff = image.tiffRepresentation, let png = NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:]) { try? png.write(to: URL(fileURLWithPath: parts[1])) }
        default: print("Unknown step \(parts[0])"); failed = true
        }
    }
    if let errors = await js("return __errors.join('\\n')") as? String, !errors.isEmpty { print("PAGE ERRORS\n\(errors)"); failed = true }
    exit(failed ? 1 : 0)
}
app.run()
