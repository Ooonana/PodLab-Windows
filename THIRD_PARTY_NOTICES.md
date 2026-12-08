# Third-party acknowledgments

- [Earshot](https://github.com/Nikoxx99/earshot), commit `3d33e10f01822c900d9d0df2597cb6386b2cc6d2`, informed the Apple BLE battery field layout. Copyright (c) 2026 Nikoxx99; see [the MIT notice](notices/Earshot-MIT.txt).
- [LibrePods](https://github.com/librepods-org/librepods) by kavishdevar and contributors documented the AirPods Accessory Protocol and the handshake, notification, and noise-control packets. [AAP Definitions](https://github.com/librepods-org/librepods/blob/main/docs/AAP%20Definitions.md).
- [Tblob18's LibrePods Windows port](https://github.com/Tblob18/librepods-windows) informed the handshake acknowledgment. No LibrePods or WPods driver code or binaries are bundled.
- The Windows self-contained package includes Microsoft's [.NET runtime](https://github.com/dotnet/runtime) and [.NET Windows Desktop Runtime](https://github.com/dotnet/winforms). Their distribution notices ship with the package.

The optional Windows WPods adapter uses the public local pipe protocol documented in
[FPNDev/wpods](https://github.com/FPNDev/wpods/blob/main/src/WPods.Service/Protocol.cs)
(GPL-3.0). No WPods executable, driver, or service is included.
