<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/banner-dark.webp">
  <img src="docs/images/banner-light.webp" width="100%" alt="Luna 月音 для MOONDROP GM01 Pro: ветка сосны над туманными горами, рисунок тушью">
</picture>

# Ваш звук. По-вашему.

Десятиполосный параметрический эквалайзер для MOONDROP GM01 Pro (GM-01 Pro). Работает без интернета.

[<picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/download-ru-dark.png"><img src="docs/images/download-ru-light.png" width="300" alt="Скачать для Windows"></picture>](https://github.com/capitalisming/Luna/releases/latest/download/LunaSetup.exe)

Бесплатно · Windows 11 · без прав администратора

[Luna](https://lunaeq.app/ru/) · [Подключение и настройка EQ](https://lunaeq.app/ru/guide/) · [Устройства](https://lunaeq.app/ru/devices/) · [English](README.md)

<br>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/window-ru-dark.webp">
  <img src="docs/images/window-ru-light.webp" width="100%" alt="Окно Luna поверх пейзажа тушью, который мягко просвечивает: эквалайзер, подключение и заряд">
</picture>

</div>

## Настройте один раз, слушайте везде

В MOONDROP Hub это делается на веб-странице. Luna работает в обычном окне Windows, без интернета,
и записывает эквалайзер в сами наушники. Каждая игра и программа звучит так, как вы выбрали, даже когда Luna закрыта.

<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/equalizer-ru-dark.webp">
  <img src="docs/images/equalizer-ru-light.webp" width="100%" alt="Кривая меняется вслед за пресетами">
</picture>

</div>

- **Пресеты.** Музыка, игры, кино и голос, в один щелчок в окне и рядом с часами.
- **Своя кривая.** Десять полос. Перетащите точку, измените ширину колесом или введите число. Сохраните как профиль.
- **Запас для усиления.** Если поднять полосу, Luna сама убавит общий уровень ровно настолько, чтобы кривая уместилась.
- **Заряд.** Всегда на виду, с предупреждением на 20 и 10 %.
- **Микрофон и наушники.** Шумоподавление, голосовые подсказки, индикатор и усиление.
- **Ничего лишнего.** Без учётной записи, браузера и интернета.

Светлая и тёмная тема. Русский, английский и китайский языки.

## Подойдёт ли к моим наушникам?

| Наушники | Работает? |
| --- | --- |
| **GM01 Pro с донглом (USB-приёмником)**, прошивка 1.5.3 | Да, работает всё |
| GM01 Pro с донглом, другая прошивка | Показывает настройки, но не меняет их |
| GM01 Pro по USB-кабелю или Bluetooth | Нет, вставьте донгл |
| GM01 Pro с донглом, который Windows показывает иначе | Пока нет, подробнее ниже |
| Другие устройства MOONDROP | Пока нет. [Что уже изучено](https://lunaeq.app/ru/devices/) |

Пока Luna проверена на одних наушниках. Другие владельцы сообщают о втором виде донгла для GM01 Pro: имя и USB ID те же,
а набор интерфейсов другой. С ним Luna пока не работает.

Помочь можно и без программирования: [предложить устройство, подтвердить прошивку или сообщить о проблеме](https://lunaeq.app/ru/contribute/).

## Установка

1. [Скачайте LunaSetup.exe](https://github.com/capitalisming/Luna/releases/latest/download/LunaSetup.exe) и откройте его.
2. Нажмите **«Установить»**.
3. Закройте MOONDROP Hub и другие программы для наушников, вставьте донгл и включите наушники.

Windows может сообщить, что защитила ваш компьютер: у Luna пока нет платной подписи. Если вы скачали файл с этой
страницы, нажмите **«Подробнее»**, затем **«Выполнить в любом случае»**.

Чтобы обновить Luna, запустите новый LunaSetup.exe, профили сохранятся. Удалить её можно в параметрах Windows, в разделе «Приложения».

> Luna — независимый проект. Он не связан с MOONDROP и не одобрен этой компанией.

---

<details>
<summary><b>Версия без установки и контрольные суммы</b></summary>

<br>

На странице [Releases](https://github.com/capitalisming/Luna/releases) есть и `Luna-0.4.0-win-x64.zip`. Распакуйте папку целиком и запустите `Luna.exe`.
Чтобы удалить её, выключите запуск вместе с Windows, выйдите из Luna в трее и удалите папку.

Рядом с каждым файлом опубликована сумма SHA-256. Сравните её со своей:

```powershell
Get-FileHash .\LunaSetup.exe -Algorithm SHA256
```

Настройки и профили обеих версий лежат в `%LOCALAPPDATA%\Luna`. После удаления Luna они остаются. Чтобы стереть и их,
удалите эту папку. .NET уже внутри, ничего догружать не нужно.

</details>

<details>
<summary><b>Как Luna бережёт наушники</b></summary>

<br>

- Меняет настройки только после вашего нажатия и только на проверенной прошивке.
- Читает каждое изменение обратно. Если результат не совпал, возвращает прежние значения.
- Замечает, что эквалайзер изменила другая программа, и спрашивает, прежде чем его заменить.
- Не обновляет прошивку, не сбрасывает наушники и не меняет громкость Windows.
- Журнал остаётся на вашем компьютере, серийных номеров в нём нет.

Подробности на английском: [что проверено на настоящих наушниках](docs/HARDWARE_SAFETY.md).

</details>

<details>
<summary><b>Известные ограничения</b></summary>

<br>

- Проверены одни наушники, один донгл и одна версия прошивки. Несколько устройств сразу проверены только на симуляторе.
- Пресеты — отправная точка, а не результат измерений. [Откуда взяты](docs/PROVENANCE.md).
- Обновление прошивки, громкость подсказок и низкое усиление есть только в [MOONDROP Hub](docs/HUB_COMPARISON.md).
- Файлы [Equalizer APO](https://sourceforge.net/projects/equalizerapo/) открываются и сохраняются. Luna перечислит строки, которые не подходят наушникам.
- Для прозрачного окна нужна Windows 11 22H2 или новее, x64.
- Пользуйтесь Luna в одном сеансе Windows.

</details>

<details>
<summary><b>Сборка и лицензия</b></summary>

<br>

Собрать Luna из исходников: [инструкция на английском](docs/BUILDING.md). Лицензия [MIT](LICENSE).
Файлы Microsoft в комплекте распространяются на [своих условиях](THIRD-PARTY-NOTICES.md).
</details>

<div align="center">

<br>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/mark-dark.png">
  <img src="docs/images/mark-light.png" width="120" alt="月音">
</picture>

Что-то не так? [Напишите нам](https://github.com/capitalisming/Luna/issues/new/choose)

</div>
