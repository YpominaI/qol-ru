# v2rayN QoL RU

Форк [v2rayN Desktop 7.25.6](https://github.com/2dust/v2rayN/releases/tag/7.25.6) с маршрутами для российских сайтов и настройкой zapret для TUN. В таблице можно сравнивать ноды по истории проверок. Сборка для **Windows x64** по умолчанию запускается на русском.

## Как установить

Скачайте ZIP для Windows x64 из [списка релизов](#релизы), распакуйте в отдельную папку и запустите `v2rayN.exe`. Клиент сам создаст настройки. Добавьте свои ноды или подписки.

![Главное окно v2rayN QoL RU с демонстрационными нодами, результатами проверок и меню маршрутов RUv1](docs/main-window.png)

## Что добавили

- **Маршруты RUv1.** В списке внизу окна есть «Всё», «Всё, кроме РФ», «Заблокированное» и два варианта для zapret. По умолчанию выбран штатный маршрут. Базы для стандартных пресетов входят в ZIP и доступны без скачивания. Если нужной базы нет и скачать её не удаётся, клиент предупредит и временно вернётся к штатному маршруту.
- **История проверок.** Столбец «Успехи» показывает долю успешных проверок ноды. Последние результаты видны в подсказке. Рядом с кнопками теста видны прогресс и примерное время до конца. После теста можно временно скрыть ноды без ответа или отсортировать список.
- **Столбцы и подписки.** Правый клик по заголовку открывает меню столбцов. Их ширина и порядок сохраняются. Для подписок можно включить цветовые метки и автоудаление дублей внутри группы после успешного обновления.
- **Системный прокси.** Во вкладке QoL можно настроить сброс прокси v2rayN при выходе и очистку оставшихся настроек прокси после сбоя.

## Подписки с HWID

Открытую ссылку `happ://add/` можно вставить через `Ctrl+V`. Клиент добавит её как HTTPS-подписку и включит HWID. Если у вас обычная HTTPS-ссылка с привязкой к устройству, откройте настройки подписки и отметьте **«Отправлять HWID устройства»** под адресом.

QoL RU отправляет собственный идентификатор Windows только по основному HTTPS-адресу подписки. Для панели это может быть новое устройство. Зашифрованные ссылки `happ://crypt…` открываются в Happ; для QoL RU запросите у провайдера прямой HTTPS-адрес.

## Zapret и TUN

Пресеты с пометкой `· zapret` отправляют YouTube и Discord напрямую, чтобы трафик мог обработать zapret. Сам zapret в архив не входит. Если он работает без TUN, а с TUN видео зависает или Discord не подключается:

1. Нажмите **«Настроить zapret для TUN»** под списком маршрутов.
2. Выберите Ethernet или Wi‑Fi, через который ПК выходит в интернет, и свой `.bat` из папки [Flowseal](https://github.com/Flowseal/zapret-discord-youtube).
3. Остановите старую стратегию и запустите созданную копию. Если zapret работает как служба, выберите копию при переустановке через `service.bat`.

Копия ограничивает захват WinDivert выбранным адаптером. При переходе с Ethernet на Wi‑Fi или обратно нужна копия для нового адаптера. О конфликте и его причине написано в [обсуждении Flowseal](https://github.com/Flowseal/zapret-discord-youtube/discussions/18122).

## Сборка из исходников

Нужны .NET SDK 10 и файл `v2rayN-windows-64-desktop.zip` из [релиза v2rayN 7.25.6](https://github.com/2dust/v2rayN/releases/tag/7.25.6). Из папки репозитория запустите:

```powershell
git submodule update --init --recursive
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -OfficialPackage "C:\Downloads\v2rayN-windows-64-desktop.zip"
```

Готовый ZIP появится в соседней папке `v2rayN-qol-builds`.

## Обратная связь

В [Issues](https://github.com/YpominaI/qol-ru/issues) укажите версию QoL, ядро, выбранный маршрут и состояние TUN и системного прокси. Для проблем с zapret укажите также версию Flowseal и название стратегии. Если прикладываете лог, уберите из него адреса нод, ссылки подписок и ключи.

Форк основан на [v2rayN](https://github.com/2dust/v2rayN) и распространяется по [GPL-3.0](LICENSE). Правила RUv1 берутся из [Runetfreedom](https://github.com/runetfreedom/russia-v2ray-rules-dat). Версии, исходники и лицензии файлов в ZIP перечислены в [THIRD-PARTY.md](THIRD-PARTY.md).

## Релизы

| Версия | Архив для Windows x64 |
|---|---|
| [7.25.6 QoL RU, стабильная](https://github.com/YpominaI/qol-ru/releases/tag/v7.25.6-qol.1) | [Скачать ZIP](https://github.com/YpominaI/qol-ru/releases/download/v7.25.6-qol.1/v2rayN-QoL-RU-7.25.6-windows-x64.zip) |
| [Бета 6](https://github.com/YpominaI/qol-ru/releases/tag/v7.25.6-qol-beta.6) | [Скачать ZIP](https://github.com/YpominaI/qol-ru/releases/download/v7.25.6-qol-beta.6/v2rayN-QoL-RU-7.25.6-beta.6-windows-x64.zip) |
| [Бета 5](https://github.com/YpominaI/qol-ru/releases/tag/v7.25.6-qol-beta.5) | [Скачать ZIP](https://github.com/YpominaI/qol-ru/releases/download/v7.25.6-qol-beta.5/v2rayN-QoL-RU-7.25.6-beta.5-windows-x64.zip) |
| [Бета 4](https://github.com/YpominaI/qol-ru/releases/tag/v7.25.6-qol-beta.4) | [Скачать ZIP](https://github.com/YpominaI/qol-ru/releases/download/v7.25.6-qol-beta.4/v2rayN-QoL-RU-7.25.6-beta.4-windows-x64.zip) |
| [Бета 3](https://github.com/YpominaI/qol-ru/releases/tag/v7.25.6-qol-beta.3) | [Скачать ZIP](https://github.com/YpominaI/qol-ru/releases/download/v7.25.6-qol-beta.3/v2rayN-QoL-RU-7.25.6-beta.3-windows-x64.zip) |
| [Бета 2](https://github.com/YpominaI/qol-ru/releases/tag/v7.25.6-qol-beta.2) | [Скачать ZIP](https://github.com/YpominaI/qol-ru/releases/download/v7.25.6-qol-beta.2/v2rayN-QoL-RU-7.25.6-beta.2-windows-x64.zip) |
| [Бета 1](https://github.com/YpominaI/qol-ru/releases/tag/v7.25.6-qol-beta.1) | [Скачать ZIP](https://github.com/YpominaI/qol-ru/releases/download/v7.25.6-qol-beta.1/v2rayN-QoL-RU-7.25.6-beta.1-windows-x64.zip) |
