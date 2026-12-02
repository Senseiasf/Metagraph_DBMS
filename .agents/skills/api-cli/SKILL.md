---
name: api-cli
description: Зона БЭ3: OpenAPI-контракт, MetaQuery.Application, MetaQuery.Cli, MetaQuery.Api, MetagraphClient и MetagraphStub.
---

# Скилл роли: БЭ3 (API, CLI и клиент)

## Пути файлов зоны (`Owned files`)

- `docs/api/openapi.json`
- `src/MetaQuery.Application/*`
- `src/MetaQuery.Cli/*`
- `src/MetaQuery.Api/*`
- `src/MetaQuery.Storage.Metagraph/MetagraphClient.fs`, `src/MetaQuery.Storage.Metagraph/MetagraphDto.fs`
- `tests/MetaQuery.Api.Tests/*`
- `tests/MetaQuery.Storage.Tests/MetagraphStub.fs`

## Команды проверки

```bash
dotnet test tests/MetaQuery.Api.Tests tests/MetaQuery.Cli.Tests tests/MetaQuery.Storage.Tests --configuration Release
dotnet run --project src/MetaQuery.Cli -- run --file examples/queries/students-course.mq --fixture examples/graph.fixture.json
dotnet format MetaQuery.sln --verify-no-changes
```

## Типичные ошибки зоны

- Рассинхрон генерируемого `/openapi/v1.json` со снимком `docs/api/openapi.json`.
- Неверный маппинг кодов HTTP (`200` / `400` / `413` / `422` / `503` / `500`), отсутствие заголовка `Retry-After` при `503` или утечка стектрейса в ответе `500` (в теле допустим только `correlationId` и `MQ900`).
- Логирование сырого текста запроса в `ILogger` вместо SHA-256 хеша, длины и `correlationId`.
- Неверный код возврата `MetaQuery.Cli`: обязан быть `0` при `ok = true` и `1` при ошибках/диагностике.
- Расхождение `MetagraphClient`/`MetagraphStub` с `API/Metagraph_Storage_OpenAPI.yaml` или отсутствие таймаутов и `Microsoft.Extensions.Http.Resilience`.
