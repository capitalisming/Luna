# Changelog

## 0.4.0

Luna still controls one model, the GM01 Pro. Several devices at once were tried only with simulated ones.

### Added
- A menu with every attached device. Each keeps its own connection, settings, name and battery notice.
- Device Inspector: a report about an audio device, made from what Windows already knows. Nothing is sent to the device, and the report stays on the PC until you share it.
- The curve that is on the headset stays visible as a pale line while you edit another one.
- Controls follow what the device supports. A setting that could not be read says so and no longer looks switched off.

### Changed
- A change names the device and connection it was made for. It is refused if either is no longer there.
- Settings move to a new format. The old file is kept as `luna.json.v3`. Luna 0.3.0 does not read the new one: it shows default settings and no profiles, and changes nothing. To go back, exit Luna and put the copy in place of `luna.json` in `%LOCALAPPDATA%\Luna\Desktop`.
- Luna needs about 7 MB less memory in the tray.
- Equalizer APO files: `1.000 Hz` is one kilohertz and a comma is a decimal mark, as in Equalizer APO itself.

### Fixed
- The result of a failed change stays visible until you refresh, also when the receiver is unplugged.
- A curve drawn for one device cannot be applied to another.
- A change that sleep overtook before it was sent says so. It looked as if it had been applied.
- Another headset or receiver in the same USB port gets its own connection, and its own name and settings.
- One damaged value in the settings file no longer hides the saved curves. Luna takes what is missing from the backup.
- A driver that never answers does not keep Luna running after you close it.

## 0.3.0

### Added
- LunaSetup.exe: installs for the current user, updates over an older version, keeps settings and can be removed in Windows Settings.
- Your own EQ profiles: save, rename, delete and apply them in the window and in the tray.
- Equalizer APO files: open and save preamp, peak and shelf filters. Lines that do not fit are listed.
- A tray panel with the battery, presets and profiles.
- Notices at 20 and 10 % battery, and an option to start with Windows.
- A transparency setting and short transitions that follow the Windows animation setting.

### Changed
- Luna is under the MIT license.
- Luna reads the EQ again before it writes. A curve set by another program is replaced only after Apply.
- The preamp rises only after all bands were read back. A switch to a louder curve takes about a second longer to reach its level.
- Questions, tool tips, scroll bars and menus have Luna's own look.
- The simulator starts only with `--simulator`.

### Fixed
- A silently lost frame could leave the curve louder than intended.
- An error such as "access denied" in the middle of a write skipped the rollback.
- The result of a write was lost when Windows went to sleep.
- Damaged settings, blocked start-up and a cable next to the receiver no longer stop Luna.

## 0.2.0

First version with live control of the GM01 Pro: equalizer, presets, microphone noise reduction, indicator, voice
prompts, gain and battery. English, Russian and Chinese.
