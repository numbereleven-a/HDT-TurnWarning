# Turn Warning

[**English**](README.md)

> [!IMPORTANT]
> **Официальная поддержка плагинов в Hearthstone Deck Tracker (HDT) отключена 30 ноября 2026 года.**
>
> В версиях HDT 1.61+ этот плагин работает в связке с **[HDT-Plugin-Loader](https://github.com/numbereleven-a/HDT-Plugin-Loader)** (портативный лаунчер для Windows x64, не требует прав администратора).
>
> [Скачать HDT-Plugin-Loader](https://github.com/numbereleven-a/HDT-Plugin-Loader/releases/latest) · [Официальное объявление HearthSim](https://help.hearthsim.net/en/articles/18470784-what-s-changing-about-plugins-in-hdt)

Не пропускайте старт матча или начало фазы вербовки в Полях сражений, когда Hearthstone свёрнут или находится за другим окном.

TurnWarning — плагин для [Hearthstone Deck Tracker](https://github.com/HearthSim/Hearthstone-Deck-Tracker), который показывает настраиваемое уведомление при нахождении матча Полей сражений или начале вашего хода, пока окно Hearthstone не в фокусе. Предназначен для версии HDT под Windows.

![Стили уведомлений TurnWarning](images/notification.PNG)

<img src="images/options.PNG" alt="Настройки TurnWarning" width="560">

## Возможности

- Уведомляет, когда найденный матч Полей сражений дошёл до выбора героя при свёрнутом Hearthstone
- Уведомляет о начале первой фазы вербовки после выбора героя
- Уведомляет о начале новой фазы вербовки после окончания боя
- Опционально уведомляет о начале фазы боя
- Не срабатывает ложно, если вы просто свернули Hearthstone во время уже идущей фазы вербовки
- Опционально показывает исход прошлого боя и нанесённый/полученный урон по герою
- Подсвечивает победы зелёным, поражения красным, ничьи жёлтым
- Пять вариантов макета результата боя + стандартный и компактный стили уведомления
- Поддержка пульсации окна уведомления, мигания иконки Hearthstone на панели задач и пользовательских WAV-звуков
- Настройка текста, времени показа, позиции на экране и выбора монитора

## Как это работает

TurnWarning проверяет каждое уведомление по текущему состоянию матча в HDT и состоянию окна Hearthstone. Уведомление о начале хода создаётся только при подтверждённом переходе фазы и только если в этот момент Hearthstone свёрнут или не в фокусе.

Активные уведомления автоматически закрываются, когда становятся неактуальны: при возврате в Hearthstone, начале боя, окончании матча или переходе в режим наблюдателя.

## Настройка

Откройте в окне HDT `PLUGINS -> Turn Warning` (или `PLUGINS -> Управление плагинами... -> TurnWarning -> Settings`).

Доступные параметры:

- Независимое включение/отключение окна уведомления, звука и мигания на панели задач
- Уведомление о нахождении матча (выбор героя)
- Показ результата прошлого боя и урона в одном из 5 макетов
- Пульсация уведомления (3 раза или до возврата фокуса в Hearthstone)
- Мигание кнопки Hearthstone на панели задач (3 раза или до фокуса)
- Системный звук Windows или собственный PCM WAV файл (до 5 МБ / 10 секунд)
- Выбор монитора (активный, монитор Hearthstone, основной или конкретный экран) и угла/центра экрана
- Стандартный или компактный стиль, свой заголовок и текст, длительность показа от 2 до 60 секунд
- Проверка настроек кнопкой `TEST NOTIFICATION`

## Установка (HDT 1.61+)

Поскольку 30 ноября 2026 года официальная поддержка плагинов в Hearthstone Deck Tracker была отключена, плагин устанавливается и запускается через **[HDT-Plugin-Loader](https://github.com/numbereleven-a/HDT-Plugin-Loader)**:

1. Скачайте `TurnWarning.zip` из [последнего релиза](https://github.com/numbereleven-a/HDT-TurnWarning/releases/latest).
2. Распакуйте `TurnWarning.dll` в `%AppData%\HearthstoneDeckTracker\Plugins` (или в `%AppData%\HearthstoneDeckTracker\Plugins\TurnWarning`).
3. Скачайте и распакуйте **[HDT-Plugin-Loader](https://github.com/numbereleven-a/HDT-Plugin-Loader/releases/latest)** в любую удобную папку.
4. Запустите HDT через `HDT-Plugin-Loader.exe` — настройки Turn Warning появятся в верхнем меню **`PLUGINS`**.

Если плагин не появился, откройте **Свойства** файла `TurnWarning.dll` и нажмите **Разблокировать**.

## Совместимость

- Hearthstone Deck Tracker 1.61+ (через [HDT-Plugin-Loader](https://github.com/numbereleven-a/HDT-Plugin-Loader)) и старые версии HDT 1.53.8+
- .NET Framework 4.7.2, Windows x64
- Поля сражений: Solo и Duos

## Ограничения

- Результат боя не показывается, если HDT не смог безопасно его определить (например, при неполном наблюдении боя или против уже выбывшего оппонента).
- Если выбранный монитор отключён, уведомление выводится на основной монитор.
- Плагин никогда не кликает по игре, не перехватывает фокус и не вмешивается в процесс Hearthstone.

## Скачать

[![GitHub Latest](https://img.shields.io/github/v/release/numbereleven-a/HDT-TurnWarning)](https://github.com/numbereleven-a/HDT-TurnWarning/releases/latest)
[![GitHub Downloads](https://img.shields.io/github/downloads/numbereleven-a/HDT-TurnWarning/total)](https://github.com/numbereleven-a/HDT-TurnWarning/releases)

## Лицензия

TurnWarning распространяется под лицензией [MIT](LICENSE).

## ☕ Поддержать разработку

Если проект оказался полезен, вы можете поддержать его дальнейшее развитие.

- **Boosty** — [boosty.to/numbereleven](https://boosty.to/numbereleven)
- **Telegram Wallet** — USDT в сети TON

![QR-код кошелька TON](.github/assets/TON.png)

~~~
UQCPR4mSZ_FgQ54Ng-0pHg8ZuBA3OtPQFccw9CKCyFGWBPFU
~~~

Спасибо за поддержку!
