# HamsterWeazle 1.6.0 private preview 1

Run HamsterWeazle.exe from the Windows folder with the .NET 10 Desktop Runtime installed. Leave both tool folders beside it. The preview is unsigned. Keep your normal installation and Inbox separate.

## Apple II and drive alignment

The default Windows tools are Greaseweazle 1.23 x64. Choose **Tools → Use preview tools** to opt into Keir Fraser’s experimental 1.24.dev23 build for this session. Restart or choose **Return to configured tools** to go back. The preview is for testing. Use expendable media for writes. Switching host tools does not update firmware.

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
pwsh -NoProfile -File tools/Build-PrivatePreview.ps1
```

The script uses the .NET 10 SDK and a fresh D:\BuildWork tree. It builds the Mac project for a compile check only. Smoke tests use synthetic images and hidden controls. A physical read, write, reference alignment test and native Mac qualification are still needed.

- [Stable Win64 1.23](https://github.com/keirf/greaseweazle/releases/tag/v1.23) archive SHA-256 `f409ae2411506eacecd60915c361c7bfa7293795e3e488fad4927ddd7d146464`.
- [Upstream CI run 49836008591](https://github.com/keirf/greaseweazle/actions/runs/49836008591) for [623f6d369904c60b3ba61ca9a90934d77723bfa4](https://github.com/keirf/greaseweazle/commit/623f6d369904c60b3ba61ca9a90934d77723bfa4). Win64 artifact 17017677777 SHA-256 `8f7b1bd251ed420d377efa8615479cee5049f5e6cb54705e5b05068781239f69`. Retain this expiring input privately as `PrivateInputs/Greaseweazle/greaseweazle-1.24.dev23+g623f6d369-win64.zip`. Keep the upstream COPYING and runtime notices in both tool folders. This build is for evaluation only.
- The Mac app can select a separate trusted executable under Tools. An isolated development install can be prepared with `pipx install --suffix=-hw-preview 'git+https://github.com/keirf/greaseweazle@623f6d369904c60b3ba61ca9a90934d77723bfa4'`. Choose the resulting `gw-hw-preview` launcher. Keep the standard install separate. This procedure has not been tested on a Mac.
