---
name: docs
description: Зона техписа (ТП): README, справочник языка, референс API и сценарий демонстрации.
---

# Скилл роли: ТП (техпис)

## Пути файлов зоны (`Owned files`)

- `README.md`
- `docs/language-reference.md`
- `docs/api-reference.md`
- `demo/scenario.md`

## Команды проверки

```bash
dotnet build MetaQuery.sln --configuration Release
dotnet test tests/MetaQuery.Golden.Tests --configuration Release --no-build
docker compose config
```

## Типичные ошибки зоны

- Обещание в документации синтаксиса или функций, которых нет в v0.1 или которые не покрыты `MetaQuery.Golden.Tests` (блокирующее замечание код-ревью).
- Несовпадение имён сущностей/свойств в примерах `docs/language-reference.md` и `demo/scenario.md` с `examples/graph.fixture.json`.
- Расхождение примеров запросов/ответов и HTTP-кодов в `docs/api-reference.md` со снимком `docs/api/openapi.json`.
- Устаревшие команды сборки, CLI или Docker Compose в `README.md`.
