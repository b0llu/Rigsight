# RigSight's copy of DiskInfoToolkit

This is [DiskInfoToolkit](https://github.com/Blacktempel/DiskInfoToolkit) 1.1.2 (commit 25319eae5), the version
LibreHardwareMonitorLib 0.9.6 uses, under the Mozilla Public License 2.0 (see LICENSE and THIRD-PARTY-NOTICES).

One change, in `StorageDetector.cs`: the buffer for a drive's path is at least as big as
`SP_DEVICE_INTERFACE_DETAIL_DATA`. It was only as big as the path needed, but `Marshal.PtrToStructure` always copies the
whole structure, so it read past the end. That could stop the agent whenever a device was plugged in, removed or
restarted ([#10](https://github.com/b0llu/Rigsight/issues/10)).

The build is simpler too: .NET 10 only, and the PCI and USB lists are kept compressed, as they are inside the package's DLL.

It can go once RigSight moves to a LibreHardwareMonitorLib that doesn't use DiskInfoToolkit 1.x.
