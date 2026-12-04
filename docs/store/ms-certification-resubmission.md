# Microsoft Store: resubmission after the capability denial

Certification failed on **2026-12-04** with one finding:

> **10.6.3 Capabilities** — Your request to use `unvirtualizedResources` has been reviewed and was denied
> based on the information provided. You may want to remove the restricted capability and resubmit.

We took that advice, and testing showed the capability was never doing anything for this app.

## What changed in 0.8.1.0

| | 0.8.0.0 (denied) | 0.8.1.0 (resubmitted) |
|---|---|---|
| `unvirtualizedResources` | declared | **removed** |
| `desktop6:RegistryWriteVirtualization` | `disabled` | **not declared** |
| `desktop6:FileSystemWriteVirtualization` | `disabled` | **not declared** |
| Capabilities | `runFullTrust`, `unvirtualizedResources` | `runFullTrust` only |
| `MinVersion` | 10.0.19041.0 | **10.0.22000.0** (Windows 11) |

No code was removed: browser integration still works, because it turns out the packaged app can register
the native messaging host in the real HKCU **without** the capability on Windows 11.

## Why the capability was dropped rather than justified

Microsoft's own [flexible virtualization](https://learn.microsoft.com/windows/msix/desktop/flexible-virtualization)
documentation shows that the narrower, per-location exclusions (`virtualization:ExcludedKeys`) **still require
the same restricted capability**, so "use the selective mechanism instead" was not a way to avoid approval.

Instead of arguing, we tested whether the capability was needed at all. It was not.

### Evidence: same app, capability present vs absent

Both packages are identical except for the capability and virtualization declarations. Each run: uninstall,
install, clear `HKCU\Software\Google\Chrome\NativeMessagingHosts\com.novadm.nativehost`, delete the
provisioning marker, launch **only** the packaged app, then drive the browser extension over CDP and ask the
native host for `Hello` and `Health`.

| | 0.8.0.0 with capability | 0.8.1.0 without capability |
|---|---|---|
| Registration visible in real HKCU | YES | **YES** |
| `Hello` from the extension | `ok:true` | **`ok:true`** |
| `Health` from the extension | `ok:true`, `ready:true` | **`ok:true`, `ready:true`** |

Provisioning log from the run without the capability:

```
NovaDM 0.8.1.0 starting on Microsoft Windows NT 10.0.26300.0
Packaged provisioning: native host registered from C:\Users\USER\AppData\Local\NovaDM\NativeHost\NovaDM.NativeHost.exe (exit 0).
Packaged provisioning completed for 0.8.1.0.
```

Conclusion: on Windows 11 the package's HKCU write reaches the real hive regardless of the capability, so
declaring a restricted capability was unnecessary. The previous justification described a mechanism that did
not need the permission.

## Windows 10

The Store package now requires Windows 11 (`MinVersion 10.0.22000`), because that is where the behaviour above
was verified and where the package was tested. Windows 10 is served by the standalone installer published on
GitHub (`releases/latest`), which is not a packaged app and never needed the capability. The Store listing
states the Windows 11 requirement through the normal system-requirements field.

## Cover note for the submission

Paste into **Submission options → Notes for certification**:

```
Resubmission after the 10.6.3 Capabilities finding (unvirtualizedResources denied).

The restricted capability and both write-virtualization declarations have been REMOVED from the package.
The manifest now declares only runFullTrust.

We re-tested the feature the capability was requested for - browser native messaging - with the capability
removed, and it works: after installing this package and launching it once, the app registers
HKCU\Software\Google\Chrome\NativeMessagingHosts\com.novadm.nativehost (and the Microsoft\Edge and
Mozilla\Firefox equivalents), and the companion extension's native messaging channel answers Hello and Health
successfully. No virtualization override is needed on Windows 11, so no restricted capability is requested.

Because that was verified on Windows 11, this package targets MinVersion 10.0.22000. Windows 10 users are
served by our standalone installer published on GitHub, which is not packaged and never required the
capability.

To verify: install the app, launch it once, then load the companion extension and use its toolbar popup. A
direct file URL can also be downloaded with no extension involved.
```

## After resubmitting

- The package to upload: `build\dist\NovaDM-0.8.1.0-x64.msix` (188.9 MB, unsigned — the Store signs it).
- In Partner Center, open the failed submission, replace the package, and submit.
- When it passes, install from the Store and run `build\verify\novadm-store-verify.ps1` (expect 14/14).
