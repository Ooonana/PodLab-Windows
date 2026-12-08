# PodLab for Windows: WPods-based preview

PodLab's new client is based on [WPods v0.4.5](https://github.com/FPNDev/wpods/releases/tag/v0.4.5)
(commit `06671c10a2beb8c8179cb21a697dad31a618c5e8`). The core packet decoder and local service transport are linked from the pinned upstream source. The tray UI is native WinForms. This client does not use the old PodLab BLE advertisement scanner or Linux bridge. It does not provide mic processing, mixer, nearby discovery, Apple proximity keys, or the WPods updater.

## Test it

1. This client does not install drivers or turn on Test Mode. For battery and noise control you need a compatible adapter and the already-installed, running official WPods v0.4.5 backend. Review upstream's adapter compatibility, Bluetooth takeover and rollback information before you choose to install it. A wired keyboard/mouse is useful because Bluetooth can briefly disconnect during backend setup.
2. Connect your paired AirPods to Windows. If the official WPods tray app is open, exit that app (not its Windows service); only one app can hold the same AirPods control channel.
3. Extract the ZIP and run `PodLab.Windows.exe` normally, not as administrator. Use the chooser if multiple pairs are connected. For case battery, open the lid with a bud inside. A disconnected component may legitimately have no level.
4. Use Settings to disable automatic refresh, tray refresh, or noise buttons. Disabling these only stops **PodLab** from making the corresponding requests; it does not stop or uninstall the separate WPods service or restore the stock adapter by itself.

Battery levels come from the connected AirPods' Apple Accessory Protocol reports. Noise modes can depend on model and existing AirPods settings. The app will say if a mode report was not received. The notification subscription follows WPods' saved per-pair ear detection preference when present, or WPods' normal default when none is saved; the client does not send a separate ear-detection setting command or request keys. Real AirPods and install/rollback have not yet been validated for this build.

## Build and source

Use SDK 10.0.402 (see `global.json`):

```
dotnet run --project tools/PodLab.PacketTests -c Release
dotnet publish src/PodLab/PodLab.Windows.csproj -c Release -r win-x64 --self-contained true
```

WPods is GPL-3.0. PodLab's corresponding source is included alongside this preview and retains the upstream license and notices. The client ZIP does not include WPods' driver, service, WebView2 app, audio models, or installer.
