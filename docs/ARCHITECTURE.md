# Как устроен Voxalon

[К README](../README.md)

## От сцены до игрового режима

В редакторе оба воксельных режима открываются из одной сцены, [Game.unity](../client/Assets/Game/Scenes/Game.unity). В ней `GameEntryPoint` хранит ссылки для запуска. `GameBootstrap` читает выбор из `GameProductSettings`, берёт нужный runtime-пакет и связывает мир, игрока, инвентарь и интерфейс. VoxalonOnline и Dig Through используют общий воксельный префаб. У Geometry Playground и Top Down Playground свои префабы. `ClientGameRuntimeHost` находит в них модули, запускает их по порядку и завершает при выходе из режима. [Точка входа](../client/Assets/Game/Scripts/Sessions/GameEntryPoint.cs), [настройки](../client/Assets/Game/Scripts/Sessions/GameProductSettings.cs), [GameBootstrap](../client/Assets/Game/Scripts/Sessions/GameBootstrap.cs), [хост модулей](../client/Assets/Game/Scripts/GameFramework/ClientGameRuntimeHost.cs)

Для мира и инвентаря есть общий интерфейс сессии. В офлайне `OfflineGameSession` применяет правила и пишет сохранения на месте. В онлайне `OnlineGameSession` отправляет команды и принимает состояние от сервера. Dig Through подставляет свои правила добычи и сохранения через `LocalGameServices`. Так оба режима могут использовать общие системы клиента. [Контракты](../client/Assets/Game/Scripts/Domain/Sessions/GameSessionContracts.cs), [офлайн](../client/Assets/Game/Scripts/Sessions/OfflineGameSession.cs), [онлайн](../client/Assets/Game/Scripts/Sessions/OnlineGameSession.cs), [локальные сервисы](../client/Assets/Game/Scripts/Sessions/LocalGameServices.cs)

## Что делает сервер

Игровой сервер на TypeScript поддерживает WebSocket-соединения, обновляет состояние в сетевом тике и передаёт команды игровым сервисам. Например, запрос на добычу или установку блока проверяет `block-service`. Состояние мира складывается из базового слоя, административных правок и изменений игроков. Пакеты чанков и данные игроков читаются через отдельные модули хранения. [Точка входа](../server/src/index.ts), [операции с блоками](../server/src/application/block-service.ts), [слои мира](../server/src/world-state.ts), [пакеты мира](../server/src/world-package.ts), [хранилище игрока](../server/src/player-state-store.ts)

За билеты входа отвечает `identity-service`. Для локальной игры достаточно его и игрового сервера. Отдельный control plane содержит интеграции аккаунтов, каталога и аналитики с PostgreSQL. В локальной конфигурации оба игровых процесса слушают loopback, а клиент принимает локальные WebSocket-адреса. [Identity service](../server/src/identity-service.ts), [control plane](../server/src/control-plane.ts), [миграции PostgreSQL](../server/migrations/control-plane/), [проверка адреса в клиенте](../client/Assets/Game/Scripts/Transport/NetworkManager.cs)

## Протокол и интерфейс

В протоколе сочетаются JSON-сообщения и бинарные пакеты. При подключении клиент сообщает, какие дополнительные форматы он поддерживает. Часть интерфейса строится из описаний сервера. Сервер формирует окно, сравнивает его с предыдущей версией и отправляет изменения. Unity отображает поддерживаемые элементы, а действия игрока из этих окон проверяет игровой сервер. [Протокол TypeScript](../server/src/protocol.ts), [протокол C#](../client/Assets/Game/Scripts/Networking/NetworkProtocol.cs), [состояние окон](../server/src/application/server-ui-service.ts), [разница между версиями](../server/src/application/server-ui-delta.ts#L46), [отрисовка в Unity](../client/Assets/Game/Scripts/UI/ServerPrimitiveView.cs)
