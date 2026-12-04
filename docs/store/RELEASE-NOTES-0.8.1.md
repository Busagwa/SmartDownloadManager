### NovaDM 0.8.1

The Microsoft Store release. NovaDM is now installable from the Store, signed by Microsoft: no SmartScreen
warning, and updates arrive automatically.

**Changed**
- Dropped the `unvirtualizedResources` restricted capability and both write-virtualization declarations.
  Certification rejected the capability; testing showed it was never needed - browser integration works
  without it on Windows 11. The Store package now declares `runFullTrust` only.
- The Store package targets Windows 11 (`MinVersion 10.0.22000`), which is where that behaviour was
  verified. Windows 10 users should use this installer, which is not packaged and never needed the
  capability.

**Fixed**
- First-run provisioning no longer aborts when a browser is holding `NovaDM.NativeHost.exe` open - the exact
  state during an update. It now skips identical files, tolerates locked ones, and only marks provisioning
  complete after the host exists and registered. Without this, updating with a browser running would have
  silently broken browser integration.
- The completion marker is written only after a successful registration, so a failed run retries on the next
  launch instead of believing it is done.

**Store**
- <https://apps.microsoft.com/detail/9P5CH1WTWSQW>

**Downloads**
- `NovaDM-Setup-0.8.1.exe` - Windows 10/11 x64, self-contained
- Verify with `NovaDM-Setup-0.8.1.exe.sha256.txt`