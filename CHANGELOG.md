# Changelog

## 0.3.0 (unreleased)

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
