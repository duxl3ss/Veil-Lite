# Veil Lite · Windows x64

## Первый запуск

Установите .NET Desktop Runtime 10 x64. Распакуйте весь архив в локальную папку и откройте **VeilLite.exe**. Программа не переносит настройки и пароли из других сборок. **Preview.cmd** показывает демонстрационные серверы без открытия вашей базы. **Settings.cmd** открывает настройки на демонстрационных данных.

Нажмите **Добавить** или Ctrl+N, вставьте профиль, выберите файл, отсканируйте QR-код или подтвердите адрес HTTPS-подписки. Выберите строку и нажмите **Подключить**. Во время активного сеанса выбор другого сервера переключает соединение. Ссылки, файлы и QR-коды могут содержать пароли.

- **Прокси** задаёт локальный адрес в системных настройках WinINet текущего пользователя. При отключении восстанавливаются прежние настройки. После аварийного выхода запустите клиент повторно. Программы, игнорирующие системный прокси, могут выходить в сеть напрямую.
- **TUN** работает через Wintun. В разделе **Настройки → Туннель** установите службу Veil Lite и подтвердите запрос Windows. При обычном запуске без повышения прав клиент передаёт конфигурацию службе через локальный канал. Служба остаётся установленной до удаления в настройках. Перед заменой сборки отключите туннель. Если клиент предложит обновить служебные файлы после замены, подтвердите действие отдельно.
- **RUS** включается в настройках туннеля. Соединения с российскими сайтами и подсетями из встроенных списков идут напрямую. Такие сайты видят ваш реальный IP. Режим выключен по умолчанию. Списки не загружаются из интернета.

## Приватность и сеть

- Локальная библиотека хранится в `%LOCALAPPDATA%\VeilLite\profiles.dat` и защищена DPAPI текущей учётной записи Windows. Не передавайте её другим людям. Настройки автозапуска и обработчика ссылок записываются только по выбору пользователя.
- Время текущего подключения, пинг и краткий журнал состояния нужны для интерфейса. Они не отправляются разработчику. Нет счётчиков активных пользователей Veil и выгрузки статистики трафика.
- Ctrl+T вручную измеряет задержку по TCP или ICMP. Повторное нажатие отменяет проверку. Пинг обращается к узлам напрямую и может раскрыть им адрес источника.
- Ctrl+R вручную запрашивает подписки по HTTPS. Запрос идёт без системного HTTP-прокси, cookie, заголовка с ID устройства и перенаправлений. Сервер подписки получает адрес источника и URL с ключом подписки. Провайдеры, требующие ID устройства, перенаправление или особый User-Agent, могут отказать в загрузке.
- Для импортированных JSON используются параметры конечного узла. Правила, DNS и дополнительные переходы задаются в клиенте. Профили со встроенными цепочками могут быть отклонены. Для дополнительных правил GeoIP/GeoSite поместите проверенные файлы geoip.dat и geosite.dat в папку из раздела **Дополнительно**.
- При подключении Windows и ядро могут обращаться к DNS, выбранному серверу и адресам, необходимым для ваших запросов. Приватность зависит также от правил маршрутизации, DNS, используемого протокола и провайдера.

## Релизы

В **Настройки → Общие** есть переключатель «Проверять обновления на GitHub». По умолчанию через 15 секунд после открытия окна, затем раз в сутки, клиент запрашивает метаданные последнего стабильного релиза [duxl3ss/Veil-Lite](https://github.com/duxl3ss/Veil-Lite/releases). При активном режиме прокси используется локальный прокси. GitHub видит источник запроса. Для ограничения частоты проверок клиент хранит локальное время последней попытки.

Уведомление можно закрыть. Кнопка GitHub открывает страницу релиза в браузере. Клиент ничего не устанавливает и продолжает работать без обновления. Перед ручной заменой файлов отключитесь и завершите приложение через меню в трее.

Исходники этой сборки и инструкция по сборке доступны в [репозитории форка](https://github.com/duxl3ss/Veil-Lite). Это независимая модификация Veil. Лицензии находятся в папке Licenses и рядом с Wintun.

## Авторство дизайна

Оригинальный дизайн Veil Lite · `designed by duxl3ss`

При распространении производной версии сохраняйте эту подпись в нижнем углу настроек. Условия по § 7(b) и § 7(c) GNU GPLv3 находятся в [LICENSE-DESIGN.md](https://github.com/duxl3ss/Veil-Lite/blob/main/LICENSE-DESIGN.md). В сборке для Windows они лежат рядом с текстом GNU GPL в папке `Licenses`.

## Источники данных RUS

- IP Geolocation by [DB-IP](https://db-ip.com/). Из [IP to Country Lite](https://db-ip.com/db/download/ip-to-country-lite) за декабрь 2026 года выбраны диапазоны RU, объединены соседние интервалы и выполнено точное преобразование в CIDR. Условия использования приведены в [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).
- Из [Majestic Million](https://majestic.com/reports/majestic-million) от Majestic за 28 декабря 2026 года использованы имена в выбранных зонах. Удалены показатели рейтинга и повторы, имена упорядочены. Лицензия [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/).
- В выборке [V2Fly domain-list-community](https://github.com/v2fly/domain-list-community/tree/5343d81a067f804973486eb9986977b298959363/data) учтены российские категории и ведомства. Каталог дополнен доменами сервисов в других зонах. При проверке покрытия использованы сообщения об ограничениях в [itdoginfo](https://github.com/itdoginfo/allow-domains/blob/main/src/Russia-domains-outside.lst) и [Runet Freedom](https://github.com/runetfreedom/russia-domains-list/blob/main/ru-available-only-inside).

### V2Fly domain-list-community

```text
MIT License

Copyright (c) 2018-2019 V2Ray

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
