# HamsterWeazle 1.6.0 tools

Keep Greaseweazle 1.23 configured for everyday use. The public app ships separately from the experimental Greaseweazle tools. Apple II DOS 3.3 and ProDOS work with 1.23.

## Enable the optional preview

Apple II DOS 3.1 and 3.2 and the alignment display need a build that advertises those features. Keir Fraser’s 1.24.dev23 build is experimental. Use expendable media for any test writes.

- **Windows x64**. While available, the Win64 artifact on [the upstream build page](https://github.com/keirf/greaseweazle/actions/runs/49836008591) can be downloaded with a GitHub account. Check the archive hash below, extract the entire folder separately and keep the supporting files with `gw.exe`. To make detection automatic, put that executable and its supporting files in `gw-preview` beside HamsterWeazle.
- **Mac**. With Git and pipx installed, create an isolated test launcher using the command below. HamsterWeazle checks `~/.local/bin/gw-hw-preview` first. In the file picker, use Command-Shift-G to reach a hidden folder.

```sh
pipx install --suffix=-hw-preview 'git+https://github.com/keirf/greaseweazle@623f6d369904c60b3ba61ca9a90934d77723bfa4'
```

Choose **Tools → Use preview tools**, select the trusted launcher if prompted and check the displayed path before confirming. **Return to configured tools** or restart to end the session. This leaves the normal tool selection and board firmware alone.

## Apple II and drive alignment

- **Read → Apple II → appledos.114** saves 35 tracks of 13 sectors as a 116,480-byte .d13 image. Use appledos.140 for DOS 3.3 (.do) and prodos.140 for ProDOS (.po). Both 16-sector layouts are available with stable tools. Auto Read uses physical order for an unknown 16-sector disk unless you select an order first.
- **Tools → Drive alignment** reads one cylinder and side repeatedly using gw align. Choose a reference disk of the selected format, specify the cylinder, side and number of passes, then select **Read track**. The bars measure sector recovery per sample. A problem with the medium, head condition or format can also produce poor readings. The tool neither moves adjustment screws nor certifies calibration.
- **Tools → Drive Doctor** reports the board, firmware, bandwidth, current timing and five spindle-speed samples. Insert a known-good disk. Set the device port under Device and the drive under Read → Advanced. DS3 needs confirmed firmware 1.7 or later. Leave firmware unchanged for these tests.

## Capture and recovery

- **Preserve disk** in Tools or Read → Advanced saves an original SCP in the Inbox. Choose a layout covering the physical cylinders and sides you want to preserve. Raw capture uses 3–10 revolutions. Add up to five more decoders. Each works from the same saved SCP. Tracks outside the chosen layout are not captured. A saved copy can contain missing sectors. Check the counts and reports.
- **Tools → Convert image** works offline. Choose the track format and output type, then choose a new file. To try another decoder, reopen the original SCP. A sector image cannot reproduce flux details lost in an earlier decode.
- **Reverse track data** is available for flippy disks. It reverses the track stream, without modifying the drive or compensating for a missing index pulse. Preservation applies it only to decoded copies.
- **Seek retries** in Read → Advanced adds up to five reseeks when decoding fails. Rescue Read uses the saved sector map to revisit incomplete cylinders on supported flat images. If all or none of the cylinders need attention it uses a full pass. Keep both originals and reports. A partial pass can contain padding.
- **Update Device Firmware** uses the configured tools and asks before updating the identified board. It is disabled during a preview session. No firmware or bootloader is bundled.

## Maintainer notes

Windows reproducible build command from the repository root in a new PowerShell 7.4+ process

```powershell
pwsh -NoProfile -File tools/Build-PrivatePreview.ps1 -Release
```

The script uses the .NET 10 SDK and a fresh D:\BuildWork tree. Only the executable in the public folder is for distribution. The other folder includes both test fixtures. The script also compile-checks the Mac project. See [native qualification](Mac/RELEASING.md) for Mac packaging. Smoke tests use synthetic images and hidden controls. Physical reads, writes and reference alignment still need testing.

- [Stable Win64 1.23](https://github.com/keirf/greaseweazle/releases/tag/v1.23) archive SHA-256 `f409ae2411506eacecd60915c361c7bfa7293795e3e488fad4927ddd7d146464`.
- [Upstream CI run 49836008591](https://github.com/keirf/greaseweazle/actions/runs/49836008591) for [623f6d369904c60b3ba61ca9a90934d77723bfa4](https://github.com/keirf/greaseweazle/commit/623f6d369904c60b3ba61ca9a90934d77723bfa4). Win64 artifact 17017677777 SHA-256 `8f7b1bd251ed420d377efa8615479cee5049f5e6cb54705e5b05068781239f69`. Retain this expiring input privately as `PrivateInputs/Greaseweazle/greaseweazle-1.24.dev23+g623f6d369-win64.zip`. Keep the upstream COPYING and runtime notices in both tool folders. This build is for evaluation only.
