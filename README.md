# PodLab for Windows

A small Windows 10/11 x64 tray app for AirPods. No Windows Test Mode, Secure Boot change, Windows driver, administrator install, background service, telemetry, or startup entry. This is an experimental preview, not an Apple or LibrePods release.

## Battery

Extract the Windows release ZIP and run **PodLab.Windows.exe**. Click **Check battery**, then close and reopen your AirPods case near the PC. PodLab passively listens for compatible Bluetooth LE advertisements for 10 seconds, then stops. If nothing usable arrives, it checks whether Windows has already cached a battery percentage for the connected headset. A Windows reading is a single headset percentage, not one for each bud or the case. It displays approximate battery values, generally in 10% steps. A dash means not reported. Closed cases and in-ear buds may not report. Results are nearby advertisements, not proof of ownership or a link to the paired Windows endpoint. The scanner does not save Bluetooth addresses or run in the background. Closing the window hides it to the tray; use the tray menu to exit.

## Tray Settings

Open **Settings…** from the tray or the main window. You can disable battery checks, show the last manual battery reading in the tray tooltip, and choose whether closing the window keeps PodLab running. The tooltip adds no scanning and is shown only when the last scan found one nearby device. For no resident PodLab process, choose **Exit** or turn off **Keep PodLab in the tray**.

## Optional noise control

The backend defaults to **Off** for new users. Existing valid Linux settings are carried over. Choose **Off** to remove noise controls and stop PodLab from opening any backend connection.

### WPods service (experimental)

Choose **WPods** and keep **Automatic** to use your only paired AirPods or the only connected pair. If several are connected, select the pair in Settings. For renamed AirPods, enable **Show all paired devices** and choose the device by name. No address entry, background pairing check, or extra radio scan is needed. This requires an already-installed, running [WPods service](https://github.com/FPNDev/wpods) with a compatible adapter. PodLab does not install, start, stop, reconfigure, or bundle WPods, and doesn't change Test Mode or Secure Boot. WPods itself virtualizes the Bluetooth adapter and retains its own background cost, including after you turn off the integration in PodLab.

**Check WPods connection** checks the service status without sending a noise-mode command. Each noise-control button press opens one short-lived local WPods control session. If WPods reports that its tray client already owns the session, try exiting that client without stopping the service. No noise changes are made on app start; PodLab doesn't send mic, audio, pairing-key, or unrelated setting requests to the service. This path is not yet verified against real AirPods or a live WPods service.

### Linux bridge

The Windows app does **not** open the AirPods' classic Bluetooth AAP channel itself. It can send one request to a Linux machine that already has the AirPods paired and can reach them. Do not disable Secure Boot or turn on Test Mode.

1. On the Linux side, you need Python 3.8+, BlueZ (including `bluetoothctl`), Bluetooth Classic hardware, and a normal, existing AirPods pairing. Put the supplied `bridge/podlab-noise` script in `/usr/local/bin` (or another executable PATH directory for SSH), with executable permissions. No service or pairing key copying. Do not run this as root; if normal Linux permissions do not permit the connection, stop and check the adapter/configuration first.
2. Sanity-check with `podlab-noise AA:BB:CC:DD:EE:FF transparency`, substituting your **Linux-paired** AirPods address (not the rotating address from BLE).
3. In PodLab’s Settings choose **SSH** and enter `user@hostname`, or choose **WSL** and enter the name of a distro that *already owns a separately configured Bluetooth radio*. For SSH, verify the server host key and set up normal key authentication before using the UI; the app does not accept new host keys or prompt for passwords. PodLab never claims an adapter, installs a Linux distro, starts polling, or moves the Windows adapter into WSL.
4. Enter the paired AirPods address, click **Save**, then click **ANC**, **Transparency**, **Adaptive** or **Off**. “Command sent” is not confirmation that AirPods switched. Adaptive and Off depend on model and existing AirPods options. The Linux Bluetooth connection can affect which host owns playback. Seamless simultaneous Windows audio and Linux control has not been verified.

PodLab cannot directly control ANC through a stock Windows Bluetooth adapter on its own. Battery scan, coexistence, and mode controls still need real-device validation before a stable release; no battery-life measurement is claimed.

## Build and tests

With the .NET 8 SDK:
 
```text
dotnet run -c Release --project tests/PodLab.Tests
dotnet publish src/PodLab.Windows -c Release -r win-x64 --self-contained true
python -m unittest discover -s bridge -v
```

The repository is licensed GPL-3.0. See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for provenance. AirPods is a trademark of Apple Inc.
