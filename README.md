# PodLab for Windows

A small Windows 10/11 x64 tray app for AirPods. No Windows Test Mode, Secure Boot change, Windows driver, administrator install, background service, telemetry, or startup entry. This is an experimental preview, not an Apple or LibrePods release.

## Battery

Extract the Windows release ZIP and run **PodLab.Windows.exe**. Open the case near your PC, then click **Check battery**. PodLab passively listens for compatible Bluetooth LE advertisements for about 6½ seconds, then stops. It displays approximate battery values, generally in 10% steps. A dash means not reported. Closed cases and in-ear buds may not report. Results are nearby advertisements, not proof of ownership or a link to the paired Windows endpoint. The scanner does not save Bluetooth addresses or run in the background. Closing the window hides it to the tray; use the tray menu to exit.

## Optional noise control

The Windows app does **not** open the AirPods' classic Bluetooth AAP channel itself. It can send one request to a Linux machine that already has the AirPods paired and can reach them. Do not disable Secure Boot or turn on Test Mode.

1. On the Linux side, you need Python 3.8+, BlueZ (including `bluetoothctl`), Bluetooth Classic hardware, and a normal, existing AirPods pairing. Put the supplied `bridge/podlab-noise` script in `/usr/local/bin` (or another executable PATH directory for SSH), with executable permissions. No service or pairing key copying. Do not run this as root; if normal Linux permissions do not permit the connection, stop and check the adapter/configuration first.
2. Sanity-check with `podlab-noise AA:BB:CC:DD:EE:FF transparency`, substituting your **Linux-paired** AirPods address (not the rotating address from BLE).
3. In PodLab choose **SSH** and enter `user@hostname`, or choose **WSL** and enter the name of a distro that *already owns a separately configured Bluetooth radio*. For SSH, verify the server host key and set up normal key authentication before using the UI; the app does not accept new host keys or prompt for passwords. PodLab never claims an adapter, installs a Linux distro, starts polling, or moves the Windows adapter into WSL.
4. Enter the paired AirPods address, optionally **Save**, then click **ANC**, **Transparency**, **Adaptive** or **Off**. “Command sent” is not confirmation that AirPods switched. Adaptive and Off depend on model and existing AirPods options. The Linux Bluetooth connection can affect which host owns playback. Seamless simultaneous Windows audio and Linux control has not been verified.

If Windows must directly control ANC through its only built-in adapter, this preview does not do that. NTPods uses a test-signed AAP driver; WPods uses a different system-level design, with a background service and signed USB/IP drivers that virtualize the adapter. PodLab deliberately does neither. Battery scan, coexistence, and mode controls still need real-device validation before a stable release; no battery-life measurement is claimed.

## Build and tests

With the .NET 8 SDK:
 
```text
dotnet run -c Release --project tests/PodLab.Tests
dotnet publish src/PodLab.Windows -c Release -r win-x64 --self-contained true
python -m unittest discover -s bridge -v
```

The repository is licensed GPL-3.0. See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for provenance. AirPods is a trademark of Apple Inc.
