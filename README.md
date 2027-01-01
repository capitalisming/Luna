# Luna 月音

Independent desktop companion for MOONDROP devices on Windows 11 x64. This project is not affiliated with or endorsed by MOONDROP.

**0.2.0 preview** reads link, battery and settings of the GM01 Pro and changes them only after an explicit action. Changes are enabled for firmware 1.5.3, other versions are view only. Reading, the indicator, EQ presets and the USB cable hint were tried on one physical headset. Luna works through the 2.4 GHz receiver, not over the USB cable. See [current boundary](docs/HARDWARE_SAFETY.md) for what remains unverified. See [integration review](docs/GM01_INTEGRATION.md) and [observations](docs/DEVICES.md).

## Быстрый старт

1. Распакуйте весь архив Windows x64 в отдельную папку и запустите Luna.exe. Права администратора, интернет и отдельная установка .NET не требуются.
2. Закройте другие программы для гарнитуры, подключите приёмник и включите наушники. На вкладке «Звук» появятся связь, заряд и текущая кривая. Пресет, выбранный в списке, применяется сразу. Правки на графике меняют звук только после кнопки «Применить». По USB-кабелю Luna наушниками не управляет, нужен приёмник.
3. Нажмите «Запустить симулятор», чтобы проверить тестовый уровень, сценарии ошибок и профили. Они не меняют звук. При возврате к USB Luna закроет симулятор.
4. В настройках доступны язык (русский, английский, китайский), светлая, тёмная и системная темы, поведение при закрытии и локальный журнал. По умолчанию крестик скрывает окно. Для выхода откройте меню значка Luna в трее.

## Quick start

Extract the entire portable Windows x64 ZIP. Run **Luna.exe** as a standard user. Choose the simulator on the Device page, or launch with `--simulator`. It displays synthetic data only. Right-click the tray icon to exit. Changing a local profile never sends data to a physical headset.

No account, advertising, network update check or telemetry. User data lives in `%LOCALAPPDATA%\Luna\Desktop`. Logs contain event codes, not device paths or packets. Remove the extracted folder after exit to uninstall. Keep user data if upgrading.

## Development

Start with [building](docs/BUILDING.md) and [tests](docs/TESTING.md). Then see [architecture](docs/ARCHITECTURE.md), [stack](docs/TECH_STACK.md), [contracts](docs/DEVICE_CONTRACTS.md), [hardware policy](docs/HARDWARE_SAFETY.md), [Windows](docs/WINDOWS_INTEGRATION.md), [measurements](docs/PERFORMANCE.md), [packaging](docs/PACKAGING.md) and [roadmap](docs/ROADMAP.md).

No project license has been selected. Do not treat this private preview as a licensed open-source release. The owner decides before publication. Third-party runtime terms remain applicable.
