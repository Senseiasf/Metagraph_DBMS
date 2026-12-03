---
name: lead
description: Зона тимлида (ТЛ): каркас MetaQuery.sln, CI, ArchitectureTests, Docker Compose, fixture и примеры запросов.
---

# Скилл роли: ТЛ (тимлид)

## Пути файлов зоны (`Owned files`)

- `MetaQuery.sln`, `global.json`, `Directory.Build.props`, `Directory.Packages.props`
- `.editorconfig`, `.github/workflows/ci.yml`
- `Dockerfile`, `docker-compose.yml`
- `tests/MetaQuery.ArchitectureTests/*`
- `examples/graph.fixture.json`, `examples/tests/cycle.fixture.json`
- `examples/queries/*`, `examples/expected/*`
- `docs/external-questions.md`, `demo/defense.md`

## Команды проверки

```bash
dotnet restore MetaQuery.sln
dotnet build MetaQuery.sln --configuration Release
dotnet test tests/MetaQuery.ArchitectureTests --configuration Release --no-build
dotnet format MetaQuery.sln --verify-no-changes
docker compose config
docker compose up --build --detach --wait
curl --fail http://localhost:8080/health/ready
docker compose down
```

## Типичные ошибки зоны

- Нарушение порядка `<Compile Include="..." />` в `.fsproj` (F# требует строгого порядка файлов сверху вниз).
- Указание версий NuGet-пакетов прямо в `.fsproj` вместо централизованного `Directory.Packages.props`.
- Отсутствие non-root пользователя, `wwwroot`-стадии или `healthcheck` в `Dockerfile` и `docker-compose.yml`.
- Размещение незавершённых `.mq`-примеров в `examples/queries/` вместо `examples/queries/drafts/` (ломает `MetaQuery.Golden.Tests`).
- Дубли `id` или несогласованные типы свойств в `examples/graph.fixture.json` (проверяй по разделу 4.12 `docs/04_LANGUAGE_SPEC.md`).
- Случайная запись сырого текста запроса в структурированные логи при настройке `ILogger` и OpenTelemetry.
