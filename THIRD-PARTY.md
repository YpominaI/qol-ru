# Компоненты Windows-сборки

Исходный код клиента и AmazTool: [v2rayN 7.25.6](https://github.com/2dust/v2rayN/tree/1883178b5f1e222b6c6db2782e7a3d989b7cc18f), GPL-3.0. Изменения QoL RU и скрипт сборки находятся в этом репозитории. Версия исходников соответствует тегу релиза. [GlobalHotKeys](https://github.com/2dust/GlobalHotKeys/tree/162d401dfe0140b41d1fa349b9aadb4060e739b1) подключён как подмодуль.

## Ядра и базы

Файлы в `bin` взяты из [v2rayN 7.25.6 для Windows Desktop x64](https://github.com/2dust/v2rayN/releases/tag/7.25.6). Их версии сверены со [снимком v2rayN-core-bin](https://github.com/2dust/v2rayN-core-bin/tree/5d211f6de24193216ee841bbb7cca5f929ebbb2b/v2rayN-windows-64/bin). В сборку входят следующие компоненты:

| Файл | Исходники и условия |
| --- | --- |
| `xray.exe` 26.10.10 | [Xray-core, ревизия 701af60](https://github.com/XTLS/Xray-core/tree/701af60772cda123492f86e383e1fdba066614a9), MPL 2.0 |
| `sing-box.exe` 1.14.3 | [sing-box, ревизия 7054cac](https://github.com/SagerNet/sing-box/tree/7054cac5124465ffdb145870d7c01885566711b1), GPL 3.0 или новее с дополнительным условием из лицензии проекта |
| `mihomo.exe` 1.19.29 | [mihomo, ревизия e26714a](https://github.com/MetaCubeX/mihomo/tree/e26714a181ac0e2fa803453c0a8e9a9ce94e31cb), GPL 3.0 |
| `libcronet.dll` | [Сборка Cronet для Windows](https://github.com/SagerNet/cronet-go/tree/c10c03c318db), [проект NaïveProxy](https://github.com/SagerNet/naiveproxy/tree/72a06c9fca0e2d228588c7f3074bf7efff3ff686) и [Chromium 150.0.7871.63](https://chromium.googlesource.com/chromium/src/+/refs/tags/150.0.7871.63) |
| `wintun.dll` 0.14.1 | [Wintun](https://www.wintun.net/), неизменённый официальный DLL; условия для готового бинарника входят в ZIP |
| `geoip.dat`, `geosite.dat` | [Loyalsoldier/v2ray-rules-dat](https://github.com/Loyalsoldier/v2ray-rules-dat) |
| `Country.mmdb` | [Loyalsoldier/geoip](https://github.com/Loyalsoldier/geoip), CC BY-SA 4.0; данные [GeoLite2 от MaxMind](https://www.maxmind.com/) |
| `geoip.metadb` | [MetaCubeX/meta-rules-dat](https://github.com/MetaCubeX/meta-rules-dat) |
| `bin/srss/*.srs` | [GeoIP](https://github.com/2dust/sing-box-rules/tree/rule-set-geoip) и [Geosite](https://github.com/2dust/sing-box-rules/tree/rule-set-geosite) из проекта 2dust/sing-box-rules; правила преобразованы из Loyalsoldier/v2ray-rules-dat |
| `bin/ruv1-bundled-*.dat`, `bin/srss/ruv1/*.srs` | [Runetfreedom, выпуск 202612061225](https://github.com/runetfreedom/russia-v2ray-rules-dat/releases/tag/202612061225), GPL-3.0. Сборка проверяет SHA-256 исходных архивов и баз. |

Утилита Telerik `EnableLoopback.exe` для настройки UWP в ZIP не входит. Чтобы пользоваться этим пунктом меню, поместите утилиту из официальной поставки v2rayN в папку `bin`.

## Среда выполнения и библиотеки

Сборка включает .NET и библиотеки NuGet из проектов v2rayN. Версии прямых зависимостей указаны в [Directory.Packages.props](v2rayN/Directory.Packages.props). В папке `licenses` в ZIP лежат лицензия клиента, `LICENSE-Dependencies.txt` с уведомлениями из NuGet и лицензии остальных компонентов.
