# Отчёт регрессионного тестирования и приёмки MetaQuery (QA)

Отчёт сформирован по требованиям `docs/07_PHASE_3_4_TASKS.md` (§6), `docs/05_REPO_AND_QA.md` (§5.2–5.4) и `docs/testing.md` (задачи `3.1C`, `4.1A`, `4.3C`).

---

## 1. Проверяемые ревизии и окружение

| Параметр | Значение |
| :--- | :--- |
| **Дата прогона** | 2026-12-09 (МСК) |
| **База кода (`origin/feat/task2`)** | `8c8e381` (`Merge BE3 2.2A into feat/task2`) |
| **Рабочая ветка QA** | `feat/w3-qa` (создана от `8c8e381`) |
| **Ревизия документации (`origin/docs/plan`)** | `cb35f50` (`docs: align final wave with task2 baseline`) |
| **Закреплённый OpenAPI (`DOCS_REVISION` в CI)** | `906bdfdd90ab59c384ac74f0d137047103255d45` |
| **Провайдер хранилища** | `InMemoryGraphRepository` (`examples/graph.fixture.json`, `examples/tests/cycle.fixture.json`) |
| **ОС и SDK** | Windows, `.NET SDK 10.0.401`, Fantomas `8.1.1` |

---

## 2. Выполненные команды и наблюдаемые результаты

### 2.1. Сборка, тесты и форматирование на `feat/w3-qa`

Извлечение закреплённого снимка `docs/api/openapi.json` из `906bdfdd90ab59c384ac74f0d137047103255d45`, затем полный прогон:

```bash
dotnet restore MetaQuery.sln
dotnet build MetaQuery.sln -c Release --no-restore -m:1
dotnet test MetaQuery.sln -c Release --no-build -m:1
dotnet tool restore
dotnet fantomas check src tests
```

- **`dotnet build`:** успешно, **0 предупреждений, 0 ошибок** (`TreatWarningsAsErrors=true`).
- **`dotnet fantomas check src tests`:** успешно, код возврата **0**.
- **`dotnet test`:** пройдено **240 / 240** тестов во всех 9 проектах (0 ошибок, 0 пропусков):

| Тест-проект | Пройдено | Статус | Ключевое покрытие |
| :--- | :---: | :---: | :--- |
| `MetaQuery.ArchitectureTests` | 3 / 3 | PASS | Граф ссылок `.fsproj`, отсутствие циклов, границы слоёв |
| `MetaQuery.Core.Tests` | 18 / 18 | PASS | `ValueOps`, правила `null`, `5 div 2 = 2.5m`, `MQ100–MQ900`, `Limits` |
| `MetaQuery.Syntax.Tests` | 93 / 93 | PASS | Лексер, вложенные комментарии, Unicode, полный парсер v0.1, `MQ100–MQ202`, `Int32` overflow |
| `MetaQuery.Semantics.Tests` | 28 / 28 | PASS | `MQ300–MQ309`, `MQ203`, планировщик без хранилища |
| `MetaQuery.Execution.Tests` | 24 / 24 | PASS | `ExpressionEvaluator`, базовый `PlanExecutor`, `MQ403`, `MQ406` |
| `MetaQuery.Storage.Tests` | 9 / 9 | PASS | `RepositoryContract` на `InMemoryGraphRepository` (5 методов, `PageLimit`, `cycle.fixture.json`) |
| `MetaQuery.Golden.Tests` | 34 / 34 | PASS | 4 позитивных + 29 негативных (`err-mq100..err-mq401`, в т.ч. `.params.json` и `start/end: null`) + `LoadParameters_ReadsOptionalParamsJsonFile` |
| `MetaQuery.Cli.Tests` | 15 / 15 | PASS | Внешний процесс `mq run`, `students-course`, `unknown-variable` (`MQ300` `2:7–2:9`), сквозной `--param` (`course=2`, missing/extra `MQ307`, `course=null`, non-scalar `MQ400`), `MQ403/MQ405/MQ406` |
| `MetaQuery.Api.Tests` | 16 / 16 | PASS | HTTP `200/400/413/422/503/500`, `Retry-After`, `X-Request-Id`, `correlationId`, `/health/live`, `/health/ready`, `/api/v1/examples`, `wwwroot`, сверка `/openapi/v1.json` со снимком, `MQ404`, логи без сырых запросов |

### 2.2. Живая проверка REST API и CLI (провайдер `InMemory`)

Запуск `MetaQuery.Api` локально (`InMemory`, `examples/graph.fixture.json`, `examples/queries`):

| Проверка | Ожидание | Наблюдаемый результат | Статус |
| :--- | :--- | :--- | :---: |
| `GET /health/live` | HTTP `200` | HTTP `200`, `{"status":"live"}` | PASS |
| `GET /health/ready` | HTTP `200` | HTTP `200`, `{"status":"ready","repository":"ok"}` | PASS |
| `GET /openapi/v1.json` | HTTP `200`, непустой JSON | HTTP `200`, `10019` байт (полная сверка со снимком — в `MetaQuery.Api.Tests`) | PASS |
| `GET /api/v1/examples` | HTTP `200`, список примеров верхнего уровня | HTTP `200`, `33` примера (без `drafts/`) | PASS |
| `POST /api/v1/query` (`students-course`) | HTTP `200`, 2 строки (`s-1`, `s-4`), `X-Request-Id` = `correlationId` | HTTP `200`, `["s-1","Иванов"]`, `["s-4","Кузнецова"]`, `X-Request-Id` совпадает с `correlationId` | PASS |
| `POST /api/v1/query` (`$course external`, `{"course":2}`) | HTTP `200`, 2 строки (`s-1`, `s-4`) | HTTP `200`, `["s-1","Иванов"]`, `["s-4","Кузнецова"]` | PASS |
| `mq run --file examples/queries/students-course.mq --fixture examples/graph.fixture.json` | Exit `0`, 2 строки | Exit `0`, `["s-1","Иванов"]`, `["s-4","Кузнецова"]` | PASS |
| `mq run --file examples/queries/students-empty-course.mq --fixture examples/graph.fixture.json` | Exit `0`, 0 строк | Exit `0`, `columns: ["id","name"]`, `rows: []` | PASS |
| `mq run --file examples/queries/students-missing-rating.mq --fixture examples/graph.fixture.json` | Exit `0`, `s-5` с `rating: null` | Exit `0`, `["s-5","Смирнов",null]` | PASS |
| `mq run --file examples/queries/unknown-variable.mq --fixture examples/graph.fixture.json` | Exit `1`, `MQ300` `2:7–2:9` | Exit `1`, `MQ300`, `start: 2:7`, `end: 2:9` | PASS |

### 2.3. Репетиция приёмки с чистого клона (`4.3C`, база `origin/feat/task2` `8c8e381`)

Выполнено клонирование `https://github.com/Senseiasf/Metagraph_DBMS.git` (`--branch feat/task2 --single-branch`, HEAD `8c8e381`) во временную пустую директорию, извлечение `docs/api/openapi.json` по `DOCS_REVISION=906bdfdd90ab59c384ac74f0d137047103255d45` из `.github/workflows/ci.yml` и прогон:

- `dotnet restore MetaQuery.sln` — PASS
- `dotnet build MetaQuery.sln -c Release --no-restore -m:1` — PASS (0 предупреждений, 0 ошибок)
- `dotnet test MetaQuery.sln -c Release --no-build -m:1` — PASS (**235 / 235** тестов на `8c8e381`)
- `dotnet tool restore && dotnet fantomas check src tests` — PASS
- `dotnet run --project src/MetaQuery.Cli -c Release --no-build -- run --file examples/queries/students-course.mq --fixture examples/graph.fixture.json` — PASS (exit `0`, `s-1` Иванов, `s-4` Кузнецова)

---

## 3. Проверка чеклиста код-ревью (`docs/05_REPO_AND_QA.md` §5.3)

| # | Правило чеклиста | Результат | Подтверждение |
| :---: | :--- | :---: | :--- |
| 1 | Строгий `EOF` в парсере, отсутствие пропуска хвоста | PASS | `MetaQuery.Syntax.Tests` (93 теста) + `err-mq200-*`, `err-mq201-*` |
| 2 | Нет `eval`, Reflection, генерации кода, `obj`/`JsonDocument` во внутренних типах | PASS | Статический поиск по `src/**/*.fs`: 0 совпадений `Reflection`/`Emit`/`Activator`; `JsonDocument` используется только локально при парсинге файла в `FixtureLoader.fs:98` |
| 3 | Нет склейки пользовательских параметров в текст запроса | PASS | Внешние переменные передаются через `parameters`, проверено в `Cli.Tests` и `Api.Tests` |
| 4 | Ошибки хранилища не подменяются на `[]` (`StorageError → MQ5xx / HTTP 503`) | PASS | Проверено `PostQuery_UnavailableRepository_Returns503WithRetryAfter` (`Api.Tests`) и `RepositoryContract` (`Storage.Tests`) |
| 5 | Нет тихого обрезания по лимитам (`MQ403`/`MQ404`) | PASS | Проверено в `Execution.Tests`, `Cli.Tests` (`MaxRowsExceeded_ReturnsMQ403`), `Api.Tests` (`StorageLimitExceeded_MapsMaxDescendantDepthToMQ404AndOthersToMQ403`) |
| 6 | Полный цикл для конструкций языка | **БЛОКЕР (см. §4.1)** | Парсер/семантика/план готовы, но `PlanExecutor` `2.1C` ещё не влит в `feat/task2` (`8c8e381`) |
| 7 | Документация не обещает возможностей без `Golden.Tests` | **ЗАМЕЧАНИЕ (см. §4.3)** | В `feat/task2` `README.md` ещё не обновлён командами запуска, а 12+ позитивных примеров в `examples/queries/drafts/` ждут влития `2.1C` |

---

## 4. Обнаруженные дефекты и блокеры выпуска

| ID | Серьёзность | Владелец | Описание и воспроизведение |
| :--- | :---: | :---: | :--- |
| **DEF-1** | Blocker | ТЛ / БЭ2 | **Ветка `2.1C` (`origin/feat/be2-task2` `46d395b`) не влита в `feat/task2` (`8c8e381`).** Из-за этого в базе `8c8e381` отсутствуют операторы `Expand`, `Compute`, `Sort`, `Aggregate`, `Offset`, `Limit` в `PlanExecutor.fs`, тесты батчинга (`NavigationBatchSize=200`), 12+ позитивных примеров остаются в `examples/queries/drafts/`, а `err-mq402-aggregate-type.mq` — в `examples/queries/drafts/negative/`. По read-only аудиту `origin/feat/be2-task2:tests/MetaQuery.Execution.Tests/PlanExecutorTests.fs` все требуемые матрицей тесты (`NavigationBatching_GroupsByNavigationBatchSize` для 150/450, `Descendants_ReusesRepeatedRootWithinEachBatch` с `MQ404`, `Neighbors_AllThreeDirections`, `Sort_UsesStableMultiKeyOrderingWithNulls`, `Aggregate_ProjectsOneRowOnEmptyInput`, `Aggregate_EvaluatesArithmeticAcrossAggregates` с `MQ402`, `Cancellation_InterruptsPendingStorageCall`) уже реализованы в ветке БЭ2 и готовы к проверке после слияния. |
| **DEF-2** | Blocker (для `3.1C` / интеграции ядра) | БЭ3 / БЭ2 | **`MetaQuery.Storage.Metagraph` содержит только заглушку `MetagraphPlaceholder.fs` (`3.1A`/`3.1B` не реализованы).** Невозможно запустить общий контракт `RepositoryContract` на `MetagraphRepository` поверх `MetagraphStub` и тестового хранилища ядра, а также проверить `503 + Retry-After` на управляемом HTTP-стабе. |
| **DEF-3** | Major | ТП (`3.3D`/`4.3A`) | **`README.md` в `feat/task2` (`8c8e381`) не содержит инструкций сборки, запуска CLI, API и Docker Compose** (сейчас 10 строк общего описания). Критерий `4.3C` «запуск строго по `README.md`» требует обновления `README.md` и синхронизации с командами `docs/07_PHASE_3_4_TASKS.md` §6. |

### 4.1. Сверка новых веток третьей волны на `origin` (после `8c8e381`)

| Ветка и SHA | Роль / задача | Результат аудита QA |
| :--- | :--- | :--- |
| `origin/feat/w3-3.2b-ar` (`7b4ad63`) | АР (`3.2B`, код) | Добавлено сохранение `ElementVar` через `let $alias := $element` в `SemanticValidator.fs` + 2 теста в `SemanticsTests.fs`. Не ломает текущие негативные golden-примеры (`err-mq304` использует `$s.Name`, `err-mq309` использует `return $s`); готово к интеграции вместе с `2.1C`. |
| `origin/docs/3.2b-ar` (`d9ebf3a`) | АР (`3.2B`, доки) | В `docs/04_LANGUAGE_SPEC.md` уточнён пример агрегатов (`where $s.Rating != null` совпадает с `examples/queries/drafts/aggregate-rating.mq`) и описаны псевдонимы `let $alias := $element`; в `docs/02_ARCHITECTURE.md` зафиксировано сопоставление `IGraphRepository` с `API/Metagraph_Storage_OpenAPI.yaml`. |
| `origin/docs/api-reference` (`4f73bcf`) | ТП (`3.3D`) | Уточнены `MQ400` (422) при нескалярном параметре, `Retry-After: 5` для `503` и правила `GET /api/v1/examples`. Совпадает с тестами `MetaQuery.Api.Tests`, `err-mq400-non-scalar-param.mq` и `CliTests.NonScalarParameter_ViaCliParam_ReturnsMQ400WithoutSpan`. |
| `origin/docs/w3-3.3d` (`b397eaf`) | ТП (`3.3D`/`4.3A`) | Подготовлен `demo/scenario.md`. Базовые CLI/REST-шаги и запросы (`students-course`, `students-empty-course`, `students-missing-rating`, `unknown-variable`, `--param course=2`) подтверждены прогоном. Замечание: `external-course.mq` для шага 6 веб-песочницы всё ещё лежит в `examples/queries/drafts/` (не перенесён ТЛ в `examples/queries/`). |

---

## 5. Непроверенные пункты и причины

| Пункт из `docs/07_PHASE_3_4_TASKS.md` §6 | Причина, почему не проверено в данном прогоне |
| :--- | :--- |
| `npm --prefix src/MetaQuery.Web ci && npm --prefix src/MetaQuery.Web run build` | `node` / `npm` не установлены на текущей тестовой машине. |
| `docker compose config`, `docker compose up --build --detach --wait`, `docker compose down` | Docker CLI / Docker Desktop не установлены на текущей тестовой машине. |
| Ручной сценарий в браузере (Monaco: выбор примера, `s-1`/`s-4`, подсветка `MQ300`, экспорт) | Зависит от сборки `MetaQuery.Web` (`npm`) и/или Docker Compose. |
| Контрактный прогон `MetaQuery.Storage.Tests` на `MetagraphRepository` (стаб и тестовое ядро, `3.1C`) | Заблокировано `DEF-2`: `3.1A` (`MetagraphClient`/`MetagraphStub`) и `3.1B` (`MetagraphRepository`) ещё не влиты. |
| Повторная финальная приёмка `4.3C` на итоговом релизном кандидате | Необходимо повторить на едином итоговом SHA после интеграции `2.1C`, `3.1A–3.3D` и закрытия `DEF-1`–`DEF-3`. |
