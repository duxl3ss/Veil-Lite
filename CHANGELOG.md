# Veil Lite · Changelog

[Русский](README.md) · [English](README.en.md) · [GitHub Releases](https://github.com/duxl3ss/Veil-Lite/releases)

## [v0.1.1](https://github.com/duxl3ss/Veil-Lite/releases/tag/v0.1.1) · 2026-12-29

[Скачать для Windows x64 / Download for Windows x64](https://github.com/duxl3ss/Veil-Lite/releases/download/v0.1.1/Veil-Lite-win-x64.zip) · [SHA-256](https://github.com/duxl3ss/Veil-Lite/releases/download/v0.1.1/Veil-Lite-win-x64.zip.sha256) · [Сравнить с 0.1.0 / Compare with 0.1.0](https://github.com/duxl3ss/Veil-Lite/compare/v0.1.0...v0.1.1)

### Русский

- **Подписки.** Рядом с названием появились кнопки обновления, проверки пинга и настроек. Повторный клик останавливает обновление или проверку. Пинг охватывает все серверы выбранной подписки, даже если список свёрнут или отфильтрован.
- **Названия и значки.** Из отображаемых имён серверов убрали эмодзи, флаги стран остались в отдельной колонке. Значок подписки выбирается из 26 букв по первой букве названия. Кириллица преобразуется в латиницу. Подписку можно переименовать локально, закрепить или свернуть.
- **Пинг.** Для Hysteria2, TUIC, WireGuard и других транспортов на UDP клиент измеряет задержку до узла по ICMP. Способ измерения виден в подсказке. Если узел блокирует ICMP, «н/д» само по себе не означает, что VPN недоступен.
- **Настройки.** Открываются в основном окне. При возврате сохраняется позиция в списке серверов. Нажмите `Ctrl+,`, чтобы открыть настройки, `Ctrl+S`, чтобы сохранить, или `Esc`, чтобы отменить изменения.
- **Плавность интерфейса.** Увеличили ползунок прокрутки, добавили плавную прокрутку колёсиком и исправили рамку выделения возле меню сервера. При смене выбранного сервера до подключения обновляются только затронутые строки. Обычное сохранение профилей выполняется в фоне.
- **Волна.** Анимация синхронизирована с отрисовкой окна. При подключении и во время сеанса волна реагирует на пики громкости Windows. Клиент получает только числовой уровень воспроизведения, не использует микрофон и не записывает звук. Реакцию можно отключить в **Настройки → Общие → Уменьшить анимацию**.

### English

- **Subscriptions.** Each subscription has its own refresh, latency test and settings buttons. Click again to stop a refresh or test. The test covers every server in that subscription, even when the list is collapsed or filtered.
- **Names and icons.** Imported server names appear without emoji. Country flags stay in their own column. Each subscription gets one of 26 letter icons based on its first letter, with Cyrillic transliterated into Latin. You can rename, pin or collapse a subscription locally.
- **Latency.** Hysteria2, TUIC, WireGuard and other UDP transports now use ICMP to measure host latency. Hover over the result to see the method. If a host blocks ICMP, an unavailable reading alone does not indicate VPN failure.
- **Settings.** Settings open in the main window and preserve your position in the server list. Press `Ctrl+,` to open settings, `Ctrl+S` to save or `Esc` to discard changes.
- **Responsiveness.** The scrollbar is easier to grab, the mouse wheel scrolls smoothly and the selection outline includes the server menu. Selecting a server while disconnected updates only the affected rows. Routine profile saves run in the background.
- **Wave.** Animation now follows the window’s rendering cycle. While connecting and connected, the wave reacts to peaks in Windows playback volume. Veil Lite reads a numeric level only, never accesses the microphone and records no audio. Turn on **Reduce motion** in **Settings → General** to disable the effect.

## [v0.1.0](https://github.com/duxl3ss/Veil-Lite/releases/tag/v0.1.0) · 2026-12-29

[Скачать для Windows x64 / Download for Windows x64](https://github.com/duxl3ss/Veil-Lite/releases/download/v0.1.0/Veil-Lite-win-x64.zip) · [SHA-256](https://github.com/duxl3ss/Veil-Lite/releases/download/v0.1.0/Veil-Lite-win-x64.zip.sha256)

### Русский

- Добавлен клиент для Windows x64 с системным прокси, TUN и службой Windows. После установки службы можно включать TUN без повторного запроса прав администратора.
- Совместимые серверы переключаются без перезапуска ядра. При сворачивании в трей анимация волны приостанавливается.
- Клиент не собирает статистику использования. Пинг и журнал состояния остаются на устройстве.
- Добавлен экспериментальный [режим RUS](README.md#режим-rus). Для сайтов и сетей из списка он использует прямое соединение, при котором виден реальный IP.
- Интерфейс поддерживает 12 языков. В нижнем углу настроек появилась подпись `designed by duxl3ss`.

### English

- Added a Windows x64 client with system proxy and TUN modes. After installing the Windows service, you can start TUN without another administrator prompt.
- Switching between compatible servers keeps the core running. The wave animation pauses when the app is in the tray.
- The client collects no usage statistics. Ping results and the status log stay on the device.
- Added experimental [RUS mode](README.en.md#rus-mode). It connects directly to listed sites and networks, which see your actual public IP address.
- The interface supports 12 languages. Settings now displays `designed by duxl3ss` in a bottom corner.
