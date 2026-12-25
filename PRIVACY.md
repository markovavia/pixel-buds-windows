# Privacy policy

[По-русски](#политика-конфиденциальности)

December 25, 2026. This policy covers both versions of the tray app for Pixel Buds Pro 2: the file from GitHub and the app from Microsoft Store.

**The app collects nothing about you.** It has no accounts, ads, or analytics. It talks to your earbuds over Bluetooth.

**When it goes online.** The Microsoft Store version never does. The GitHub version asks GitHub once a day for the number of the latest release, and downloads that release when you select **Update**. As with any request, GitHub sees your IP address and the app's version. The app sends nothing else. GitHub handles this under its [privacy statement](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement). To turn the daily check off, go to **Settings → App → Look for updates**.

**What it reads on your PC, and why**

- Paired Bluetooth devices and sound devices: to find your earbuds.
- Bluetooth signals from nearby devices: to notice that your case is open. Signals from other devices are ignored and not saved.
- Bluetooth entries in the Windows event log: to find out why a connection failed.
- How long the mouse and keyboard have been idle, and whether a full-screen app is running: to stay out of your way.

Battery levels, settings, firmware versions, serial numbers, and sound exposure come from the earbuds themselves and are shown on the screen.

**What it stores, on your PC only**

- Settings: your choices, the Bluetooth address of the earbuds you chose, and the last battery level of the case.
- A log for troubleshooting: when the earbuds connected, their name, battery levels, signal strength, and the results of the eartip seal check. When the log reaches 512 KB, it starts over.

The GitHub version keeps these in `%LOCALAPPDATA%\PixelBudsPC` and deletes them when you uninstall the app from Windows Settings. If you didn't install it, delete that folder yourself. The Microsoft Store version keeps them in its own folder, which Windows deletes when you uninstall the app.

**Microsoft Store.** Microsoft collects data about installs, updates, and crashes of apps from its store under the [Microsoft Privacy Statement](https://privacy.microsoft.com/privacystatement). The developer gets statistics and crash reports from Microsoft.

**Questions:** [open an issue](https://github.com/markovavia/pixel-buds-windows/issues). Please don't post your log there before removing personal details from it.

---

# Политика конфиденциальности

25 декабря 2026 года. Относится к обеим версиям приложения в трее для Pixel Buds Pro 2: к файлу с GitHub и к приложению из Microsoft Store.

**Приложение ничего о вас не собирает.** В нём нет учётных записей, рекламы и аналитики. С наушниками оно общается по Bluetooth.

**Когда оно выходит в интернет.** Версия из Microsoft Store — никогда. Версия с GitHub раз в сутки спрашивает у GitHub номер последнего выпуска и скачивает его, когда вы нажмёте **Обновить**. Как при любом запросе, GitHub видит ваш IP-адрес и версию приложения. Больше приложение ничего не отправляет. GitHub обращается с этим по своему [заявлению о конфиденциальности](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement). Ежедневная проверка отключается здесь: **Настройки → Приложение → Искать обновления**.

**Что оно читает на компьютере и зачем**

- Сопряжённые Bluetooth-устройства и звуковые устройства — чтобы найти ваши наушники.
- Сигналы Bluetooth-устройств рядом — чтобы заметить, что кейс открыт. Сигналы чужих устройств пропускаются и не сохраняются.
- Записи о Bluetooth в журнале событий Windows — чтобы понять, почему не удалось подключиться.
- Сколько времени не трогали мышь и клавиатуру и открыто ли что-то на весь экран — чтобы не мешать.

Заряд, настройки, версии прошивки, серийные номера и звуковую нагрузку сообщают сами наушники, приложение показывает их на экране.

**Что оно хранит, и только на вашем компьютере**

- Настройки: ваш выбор, Bluetooth-адрес выбранных наушников и последний известный заряд кейса.
- Журнал для разбора ошибок: когда наушники подключались, их имя, заряд, сила сигнала и результаты проверки посадки. Когда журнал дорастает до 512 КБ, он начинается заново.

Версия с GitHub держит их в папке `%LOCALAPPDATA%\PixelBudsPC` и удаляет, когда вы удаляете приложение в параметрах Windows. Если вы его не устанавливали, удалите эту папку сами. Версия из Microsoft Store держит их в своей папке, Windows удаляет её вместе с приложением.

**Microsoft Store.** Данные об установках, обновлениях и сбоях приложений из магазина собирает Microsoft по своему [заявлению о конфиденциальности](https://privacy.microsoft.com/privacystatement). Разработчик получает от Microsoft статистику и отчёты о сбоях.

**Вопросы:** [напишите здесь](https://github.com/markovavia/pixel-buds-windows/issues). Прежде чем выкладывать журнал, уберите из него личное.
