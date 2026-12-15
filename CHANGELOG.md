# PC Doctor v0.4.0

PC Doctor is a portable, read-only utility for Windows 10 and 11. Download **PCDoctor.exe** and open it. The release is unsigned and uses the Windows .NET Framework.

- See hardware specs, free storage, and reported battery health.
- View Windows Update results in a complete phone-style popup with the Windows device name, live date and time, and current battery percentage.
- Ask an offline assistant about the results.
- Inspect a selected EXE or MSI for likely architecture mismatches, signature status, and matching Microsoft Defender history.

Background update checks are off by default. PC Doctor searches for updates and displays the results. Installing and restarting are handled separately through Windows. Installer inspection does not run the installer or establish whether it contains malware.

The v0.4.0 live test found five Windows updates. All five were present in the scrollable popup, the entire frame fit inside the desktop work area, and Windows Update recorded no installation during the test.
