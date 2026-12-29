# Veil Lite · Changelog

[Русский](README.md) · [English](README.en.md) · [GitHub Releases](https://github.com/duxl3ss/Veil-Lite/releases)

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
