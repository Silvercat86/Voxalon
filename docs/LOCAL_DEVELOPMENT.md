# Локальный запуск

[К README](../README.md)

## Клиент Unity

Открой папку `client/` в Unity **6000.4.6f1**. Unity подтянет пакеты из своего реестра и NativeWebSocket из закреплённой Git-ревизии. Если редактор пишет, что Git не найден, проверь `git --version` в новом терминале. В Windows путь к бинарнику покажет `where.exe git`. После изменения `PATH` полностью закрой Unity и Unity Hub и открой их снова.

Открой [Game.unity](../client/Assets/Game/Scenes/Game.unity). До входа в Play Mode выбери **Tools > Voxalon > Play Mode > Profile > Development Menu**. В меню **Tools > Voxalon > Games** выбери **VoxalonOnline** для **Offline** или **Dig Through** для **Play**.

## Сервер без Unity

Нужны Node.js **22 или новее** и npm. Из папки `server/` установи зависимости и запусти тесты.

```sh
npm ci
npm test
```

Для быстрой проверки запусти сервер с пустым миром.

```sh
npm run build
node --env-file=.env.example dist/index.js
```

Открой [127.0.0.1:3000/internal/readyz](http://127.0.0.1:3000/internal/readyz). Ожидаемый ответ - HTTP 200. Перед запуском мультиплеера останови этот процесс, чтобы освободить порт 3000.

## Мультиплеер на одной машине

1. После сборки из папки `server/` один раз сгенерируй пару ключей Ed25519.

   ```sh
   node dist/identity-keygen.js .secrets/identity-private.pem .secrets/identity-public.pem
   ```

   Скрипт не перезаписывает пару. Закрытый ключ читает `identity-service`, а открытый должны видеть оба процесса. Папка `.secrets/` игнорируется Git.

2. В двух терминалах из папки `server/` запусти по одной команде.

   ```sh
   node --env-file=.env.identity.example dist/identity-service.js
   node --env-file=.env.multiplayer.example dist/index.js
   ```

   Проверь [сервис билетов на 3100](http://127.0.0.1:3100/readyz) и [игровой сервер на 3000](http://127.0.0.1:3000/internal/readyz). Игровой сервер возьмёт [плоский тестовый мир](../server/fixtures/local-world.json) и потребует подписанный билет. В обоих примерах используются ID сервера `local-docker` и кластера `local-test`. Если переменные текущего терминала переопределяют настройки из этих файлов, открой чистый терминал.

3. Открой **VoxalonOnline** в профиле **Development Menu**, нажми **Online** и выбери локальный сервер. В профиле **Public UI + Local Docker** вход называется **Play**. Для второго игрока открой отдельный Player или копию проекта на той же машине и используй другую гостевую учётную запись.

4. Проверь, что в мире видны два разных игрока, движения и изменение блока совпадают на обоих клиентах. Сервер пишет локальное состояние в `server/data/`. Остальные шаги собраны в [чеклисте Unity](UNITY_CHECKLIST.md).

Обычные серверные тесты работают с временными данными. Отдельный интеграционный тест PostgreSQL рассчитан на Compose-окружение за пределами этой копии.
