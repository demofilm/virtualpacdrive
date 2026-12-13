usbip-win2 0.9.8.1 (x64) - the USB/IP client driver for Windows
===============================================================

Source:    https://github.com/vadimgrn/usbip-win2  (release 0.9.8.1, file USBip-0.9.8.1-x64.exe)
Licence:   BSD 2-Clause (LICENSE.txt in this folder)
Signature: Authenticode, signed "Cloudyne Systems"; the kernel driver inside carries a Microsoft attestation signature.
SHA-256:   see SHA256.txt (build\build.ps1 checks the file against it before it is put in the installer; if the file is
           missing, the build downloads it from the release page above)

Virtual PacDrive uses it to turn its own USB/IP server (127.0.0.1:3240) into virtual PacDrive USB devices that MSME can find.
The installer runs it silently (/VERYSILENT /NORESTART) when the user ticks "Install the USB driver for MSME".
To update: download the new installer from the releases page, check its signature, replace the file here and update SHA256.txt
and the file name in NOTICE.txt.
