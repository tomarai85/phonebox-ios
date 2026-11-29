import SwiftUI
import PhoneBoxKit

struct RootView: View {
    @EnvironmentObject private var pairing: PairingStore

    var body: some View {
        Group {
            if let computer = pairing.computer {
                PanelScreen(computer: computer)
                    .id(computer.id)
            } else {
                UnpairedView()
            }
        }
        .task {
            // Local build: `devicectl device process launch ... -pairLink <link>` pairs without the camera.
            // The claim still pins the certificate fingerprint carried in the link.
            guard pairing.computer == nil,
                  let raw = UserDefaults.standard.string(forKey: "pairLink"),
                  let link = PairLink(urlString: raw) else { return }
            await pairing.pair(with: link)
        }
    }
}

/// The panel shares the screen with a toolbar for the paired computer's details and Forget.
private struct PanelScreen: View {
    let computer: PairedComputer
    @EnvironmentObject private var pairing: PairingStore
    @State private var showingOptions = false
    @StateObject private var usb: USBLink

    init(computer: PairedComputer) {
        self.computer = computer
        _usb = StateObject(wrappedValue: USBLink(computer: computer))
    }

    /// The panel fills the screen. The notch keeps a strip free (the top in portrait, a side in landscape, where the
    /// panel's CSS pads its widgets by `env(safe-area-inset-left/right)`), and the panel's one control sits there,
    /// over no widget.
    var body: some View {
        GeometryReader { proxy in
            let insets = proxy.safeAreaInsets
            let size = CGSize(
                width: proxy.size.width + insets.leading + insets.trailing,
                height: proxy.size.height + insets.top + insets.bottom
            )
            ZStack(alignment: .topLeading) {
                Color.black
                PanelView(computer: computer, usb: usb)
                    .padding(.top, insets.top)
                optionsButton
                    .position(Self.optionsCenter(in: size, insets: insets))
            }
            .ignoresSafeArea()
        }
        .persistentSystemOverlays(.hidden)
        .onAppear(perform: keepAwakeWhileCharging)
        .onReceive(NotificationCenter.default.publisher(for: UIDevice.batteryStateDidChangeNotification)) { _ in keepAwakeWhileCharging() }
        .onReceive(NotificationCenter.default.publisher(for: UIApplication.didBecomeActiveNotification)) { _ in keepAwakeWhileCharging() }
        .onDisappear { UIApplication.shared.isIdleTimerDisabled = false }
        .sheet(isPresented: $showingOptions) {
            ComputerOptionsView(computer: computer, usb: usb) {
                showingOptions = false
                pairing.forget()
            }
        }
    }

    private static let optionsSize: CGFloat = 34

    /// The top strip beside the notch in portrait, the trailing strip's bottom in landscape, else the bottom
    /// trailing corner.
    private static func optionsCenter(in size: CGSize, insets: EdgeInsets) -> CGPoint {
        let half = optionsSize / 2
        if insets.top >= optionsSize + 6 {
            return CGPoint(x: size.width - insets.trailing - 14 - half, y: insets.top / 2)
        }
        if insets.trailing >= optionsSize + 6 {
            return CGPoint(x: size.width - insets.trailing / 2, y: size.height - max(insets.bottom, 8) - half)
        }
        return CGPoint(x: size.width - 10 - half, y: size.height - max(insets.bottom, 8) - half)
    }

    private var optionsButton: some View {
        Button {
            showingOptions = true
        } label: {
            Image(systemName: "ellipsis")
                .font(.system(size: 14, weight: .semibold))
                .foregroundStyle(.white.opacity(0.75))
                .frame(width: Self.optionsSize, height: Self.optionsSize)
                .contentShape(Circle())
        }
        .buttonStyle(.plain)
        .modifier(GlassCircle())
        .accessibilityLabel("Paired computer options")
    }

    /// A phone on the desk charger keeps the panel lit, as the Android app does with standby off; off the charger,
    /// Auto-Lock works as usual.
    private func keepAwakeWhileCharging() {
        UIDevice.current.isBatteryMonitoringEnabled = true
        UIApplication.shared.isIdleTimerDisabled = [.charging, .full].contains(UIDevice.current.batteryState)
    }
}

private struct ComputerOptionsView: View {
    let computer: PairedComputer
    @ObservedObject var usb: USBLink
    var onForget: () -> Void
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            Form {
                Section("Computer") {
                    LabeledContent("Name", value: computer.name)
                    LabeledContent("Addresses", value: computer.hosts.joined(separator: ", "))
                    LabeledContent("Port", value: String(computer.port))
                }
                Section("Certificate") {
                    Text(computer.fingerprint)
                        .font(.system(.caption, design: .monospaced))
                        .textSelection(.enabled)
                    LabeledContent("Check code") {
                        Text(computer.checkCode).monospaced()
                    }
                }
                Section {
                    LabeledContent("USB cable", value: usb.isConnected ? "Connected" : "Not connected")
                } footer: {
                    Text("The desktop agent carries the cable link automatically; keep it running. USB reuses this pairing's certificate and token, so no Wi-Fi network is needed once the app is paired.")
                }
                Section {
                    Button("Forget this computer", role: .destructive) {
                        onForget()
                        dismiss()
                    }
                } footer: {
                    Text("The pairing lives in the iOS Keychain. Forgetting it removes the agent token from this iPhone.")
                }
            }
            .navigationTitle("Paired computer")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("Done") { dismiss() }
                }
            }
        }
        .presentationDetents([.medium, .large])
    }
}

/// iOS 26's Liquid Glass behind a round control; a material on earlier systems.
private struct GlassCircle: ViewModifier {
    func body(content: Content) -> some View {
        if #available(iOS 26.0, *) {
            content.glassEffect(.regular.interactive(), in: Circle())
        } else {
            content.background(.ultraThinMaterial, in: Circle())
        }
    }
}
