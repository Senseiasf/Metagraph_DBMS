---
name: execution-storage
description: Зона БЭ2: MetaQuery.Storage.InMemory, MetaQuery.Execution, MetagraphRepository и контрактные тесты хранилищ.
---

# Скилл роли: БЭ2 (исполнение и хранилища)

## Пути файлов зоны (`Owned files`)

- `src/MetaQuery.Storage.InMemory/*`
- `src/MetaQuery.Storage.Metagraph/MetagraphRepository.fs`
- `src/MetaQuery.Execution/*`
- `tests/MetaQuery.Storage.Tests/*` (кроме `MetagraphStub.fs`, зона БЭ3)
- `tests/MetaQuery.Execution.Tests/*`

## Команды проверки

```bash
dotnet test tests/MetaQuery.Storage.Tests tests/MetaQuery.Execution.Tests --configuration Release
dotnet format MetaQuery.sln --verify-no-changes
```

## Типичные ошибки зоны

- N+1 вызовы `IGraphRepository` вместо пакетного сбора кортежей по `NavigationBatchSize` (200).
- Зацикливание `GetDescendants` на `examples/tests/cycle.fixture.json`: нужен BFS с `visited`-множеством, проверкой `maxDepth` и исключением самого `rootId`.
- Возврат `0` строк вместо `1` строки на пустой выборке для агрегатных запросов (`count` → `0`, `sum` → `0`, `min`/`max` → `null`).
- Неустойчивая сортировка в `Sort` или неверный порядок `NullValue` (`null` — наибольшее значение: последний при `ascending`, первый при `descending`).
- Подмена сбоя провайдера пустым списком `[]` вместо проброса `StorageError`.
- Тихое обрезание результата вместо `MQ403`/`MQ404` при превышении `MaxRows`, `MaxSourceRows`, `MaxDescendantDepth` или игнорирование `CancellationToken` (`MQ406`).
