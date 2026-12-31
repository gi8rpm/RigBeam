# RigBeam

Made by GI8RPM.

Windows program that lets several radios share one Ultrabeam antenna through an RCU-06 controller. Each radio is read
through Hamlib (included) or OmniRig, as chosen in Settings; the selected one tunes the antenna over the RCU-06 USB port.

How to use it: [installer/Guide.txt](installer/Guide.txt).

Download: [latest release](https://github.com/gi8rpm/RigBeam/releases/latest), `RigBeam-Setup.exe`.

## Making a change

Push to `main`. GitHub builds it on Windows, runs the tests, installs and starts it, and then publishes a release.
Installed copies find the release within about four hours, or at once with **Settings > Check for updates**. They install
it when the user chooses **Restart to update** or the next time RigBeam starts. If the build or a test fails, nothing is
published. Changes to `.md` files alone do not make a release.

The version is the number in `VERSION` plus the build number, such as 1.1.7. To go back to older code, revert the commit
and push; copies only ever move to a higher version.

Updates come from this repository's public releases, so anyone who can push here can change the program on every PC that
runs it. Keep two-factor sign-in on. The update address is in `src/Updater.cs`.

## Build by hand

- **Windows:** run `build.bat`. It uses the C# compiler that is part of Windows, so nothing needs installing.
  For the installer, install [NSIS](https://nsis.sourceforge.io) and run `makensis installer\RigBeam.nsi`.
- **Linux:** `NETREF=/path/to/reference-assemblies/v4.5 ./build.sh`, then `makensis installer/RigBeam.nsi`.

The code is C# 5 for .NET Framework 4.5, so it builds and runs on any Windows 10 or 11 PC.

## Code

| File | What it does |
|---|---|
| `src/RcuProtocol.cs` | RCU-06 packets, from Ultrabeam's USB port description |
| `src/RcuTransport.cs` | Serial port, and the simulator |
| `src/FollowLogic.cs` | Decides when the antenna moves |
| `src/Hamlib.cs` | Runs one `rigctld` per radio and polls it |
| `src/OmniRig.cs` | Reads radios through OmniRig instead |
| `src/Engine.cs` | Connects the radios to the antenna |
| `src/Updater.cs` | Downloads and installs new releases |
| `src/MainForm.cs`, `RadioCard.cs`, `RadioDialog.cs`, `SettingsDialog.cs`, `DiagnosticsPanel.cs`, `OmniRigDialog.cs`, `Theme.cs` | Windows |

## Tests

`build.sh` also builds `Tests.exe`: `Tests.exe tests/hamlib-models.txt SIMULATOR` runs the logic tests, then the whole
engine with two Hamlib dummy radios. Give a serial port in place of `SIMULATOR` only with `tests/rcu06_emulator.py`
behind it. **With a real RCU-06 the tests move the antenna.**
`OMNIRIG` tests the OmniRig side against `tests/FakeOmniRig.cs`. Registering that replaces a real OmniRig's registration,
so use it only on a test machine.

Element lengths (command 12) are stored permanently by the controller. `Engine.DoSetLengths` holds all the checks; keep
any new way of changing them behind it.

Hamlib is included unmodified; see `third-party/hamlib/README.txt` for its licences.
