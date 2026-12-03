---
name: qa
description: Зона QA: матрица тестирования, golden-тесты, CLI smoke-тесты и отчёт регрессии.
---

# Скилл роли: QA (тестирование)

## Пути файлов зоны (`Owned files`)

- `docs/testing.md`, `docs/regression-report.md`
- `tests/MetaQuery.Golden.Tests/*`
- `tests/MetaQuery.Cli.Tests/*`

## Команды проверки

```bash
dotnet test MetaQuery.sln --configuration Release
dotnet test tests/MetaQuery.Golden.Tests tests/MetaQuery.Cli.Tests --configuration Release --no-build
```

## Типичные ошибки зоны

- Сравнение человекочитаемого текста `message` в `MetaQuery.Golden.Tests` вместо `columns`, `rows` и диагностики (`code`, `start`, `end`).
- Захват каталога `examples/queries/drafts/` в прогон `MetaQuery.Golden.Tests`.
- Пропуск проверки, что у каждого `examples/queries/*.mq` есть парный `examples/expected/*.json`.
- Отсутствие проверки точных координат ошибок (например, `MQ300` на `2:7–2:9` в `unknown-variable.mq`) и кода выхода процесса `mq run` (`0` vs `1`).
- Отсутствие в наборе негативных проверок на `MQ100–MQ406`, `MQ202` и пакетную навигацию (`NavigationBatchSize`).
