# Security

## Reporting a problem

Please use **Security > Report a vulnerability** in this repository instead of a public issue. Include the version, which is on the Settings page, and the steps to repeat it.

## What the app does as administrator

- Reads and sets fans, temperatures and the charge limit through the interfaces that Dell puts in the BIOS (WMI). It installs no driver.
- Changes the active power plan, the screen refresh rate and the GPU clock limit, and puts them back when you quit.
- Turns services, startup entries and a few Windows options on or off, only after you click. The previous value is saved first, in `HKLM\SOFTWARE\RigTrim\Changes`, where only an administrator can write.
- Creates scheduled tasks only for **Start With Windows** and **Keep It Off**. Both run a copy in Program Files, which other programs cannot replace without permission.
- Deletes files only from the list on the Disk tab, after you confirm, and without following links.

## How it protects itself

- It has no code that connects to a network. `Tests.cs` looks for it in the built program.
- It does not open files on other computers. A startup entry that points to one is only shown as text.
- Its own calls load Windows libraries from System32, and library searches leave out the folder that the program is in.
- Windows tools are always started by their full path.
- Settings and backups are treated as untrusted. Large or deeply nested files are refused, and every value is brought back into its range.
- Links in place of the settings folder or its files are removed when the app starts.

## Known limits

- The program is not signed with a certificate. Check it with `SHA256SUMS.txt`.
- Like any administrator program that is not installed, it can be replaced while it is closed if another program can write to its folder. Keep it in a folder that only you use, or turn on **Start With Windows**, which uses the copy in Program Files.
