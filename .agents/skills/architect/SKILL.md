---
name: architect
description: Зона архитектора (АР): контракты MetaQuery.Core, семантический анализ, планировщик и архитектурные спецификации.
---

# Скилл роли: АР (архитектор)

## Пути файлов зоны (`Owned files`)

- `src/MetaQuery.Core/*`
- `tests/MetaQuery.Core.Tests/*`
- `src/MetaQuery.Semantics/*`
- `tests/MetaQuery.Semantics.Tests/*`
- `docs/02_ARCHITECTURE.md`, `docs/04_LANGUAGE_SPEC.md`

## Команды проверки

```bash
dotnet build MetaQuery.sln --configuration Release
dotnet test tests/MetaQuery.Core.Tests tests/MetaQuery.Semantics.Tests tests/MetaQuery.ArchitectureTests --configuration Release --no-build
dotnet format MetaQuery.sln --verify-no-changes
```

## Типичные ошибки зоны

- Попадание F# discriminated unions или `option` в публичные DTO `src/MetaQuery.Core/EngineContracts.fs` (должны быть только плоские типы для `System.Text.Json`/OpenAPI).
- Добавление в `MetaQuery.Core` зависимостей от FParsec, ASP.NET Core, HTTP или файловой системы.
- Ошибки в `ValueOps.fs`: `Integer div Integer` должен давать `DecimalValue` (`5 div 2 = 2.5m`), `null < 5` → `Ok false`, `NullValue` — наибольшее значение в `tryCompare`, деление на 0 или `NullValue` в арифметике → `Error`.
- Реализация `SemanticValidator` одним монолитом вместо независимых правил (паттерн Specification) с возвратом `Result<ValidatedQuery, Diagnostic list>`.
- Обращение к `IGraphRepository` из `MetaQuery.Semantics` (семантика должна работать полностью без хранилища).
- Приём в `Planner.fs` сырого `QueryAst` вместо `ValidatedQuery`.
