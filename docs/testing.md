# План тестирования и матрица покрытия MetaQuery (QA)

Документ сопоставляет каждую строку матрицы тестирования из [docs/05_REPO_AND_QA.md](05_REPO_AND_QA.md) (раздел 5.2) с целевым тест-проектом, конкретными тестами, файлами фикстур/примеров, командами проверки и текущим статусом готовности.

Матрица отражает фактическое покрытие на базе `origin/feat/task2` (`8c8e381`, включая влитый `2.2A`) и ветки `feat/w3-qa` (третья волна QA). В колонке «Оставшаяся работа» указаны задачи, ещё не влитые в `feat/task2` (`2.1C`, `3.1A–3.3D`, финальная приёмка `4.3C`).

---

## 1. Таблица покрытия матрицы тестирования (по разделу 5.2)

| Строка матрицы (`05_REPO_AND_QA.md` §5.2) | Тест-проект | Имя теста / набора | Файл примера / фикстуры | Статус | Оставшаяся работа |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **ArchitectureTests:** нет циклов зависимостей `.fsproj` | `tests/MetaQuery.ArchitectureTests` | `ProjectGraphHasNoCycles` | `*.fsproj` | Выполнено | — |
| **ArchitectureTests:** `MetaQuery.Core` без внешних/слоевых зависимостей | `tests/MetaQuery.ArchitectureTests` | `LayerBoundariesArePreserved` | `src/MetaQuery.Core/MetaQuery.Core.fsproj` | Проверяются ссылки на проекты Core | — |
| **ArchitectureTests:** `Syntax`/`Semantics`/`Execution`/`Storage.*` не ссылаются друг на друга | `tests/MetaQuery.ArchitectureTests` | `LayerBoundariesArePreserved` | `src/MetaQuery.*/MetaQuery.*.fsproj` | Выполнено | — |
| **Core.Tests:** все пары типов в `ValueOps` (`tryCompare`, `tryCompareOrder`, `tryArithmetic`) | `tests/MetaQuery.Core.Tests` | `ValueOpsTests.Compare_AllTypePairs`, `CompareOrder_EvaluatesEachOperator`, `Arithmetic_AllNumericPairs`, `Arithmetic_RejectsEveryNonNumericTypePair` | — (unit-тесты) | Выполнено | — |
| **Core.Tests:** правила `null` (`null = null`, `null != 5`, `null < 5` → `false`, сортировка `null` наибольший) | `tests/MetaQuery.Core.Tests` | `ValueOpsTests.NullSemantics_EqualityOrderingAndSorting` | — (unit-тесты) | Выполнено | — |
| **Core.Tests:** `5 div 2 = 2.5m` (`Integer div Integer -> Decimal`) и деление на `0` | `tests/MetaQuery.Core.Tests` | `ValueOpsTests.Divide_IntegersYieldDecimal`, `DivisionAndModulo_ByZeroReturnError` | — (unit-тесты) | Выполнено | — |
| **Core.Tests:** все коды диагностики `MQ100–MQ900` и классификатор | `tests/MetaQuery.Core.Tests` | `DiagnosticsTests.AllCodes_AreDefinedAndClassified` | — (unit-тесты) | Выполнено | — |
| **Core.Tests:** валидация `Limits` (`> 0` и значения по умолчанию из §2.5) | `tests/MetaQuery.Core.Tests` | `LimitsTests.Defaults_MatchTheArchitecture`, `Validate_AcceptsOneForEveryLimit`, `Validate_ReportsEveryNonPositiveLimit` | — (unit-тесты) | Выполнено | — |
| **Syntax.Tests:** все источники (`elements`, `neighbors`, `children`, `descendants`) и `let` | `tests/MetaQuery.Syntax.Tests` | `ParserTests` (93 теста в `MetaQuery.Syntax.Tests`) | `examples/queries/students-course.mq`, `examples/queries/drafts/*.mq` | Выполнено (`2.1A`) | — |
| **Syntax.Tests:** приоритеты операторов (`not $a = $b`, неассоциативность сравнений `a = b = c`) | `tests/MetaQuery.Syntax.Tests` | `ParserTests` (приоритеты, неассоциативность, `Int32` overflow) | `examples/queries/err-mq200-non-assoc-comparison.mq` | Выполнено (`2.1A`) | — |
| **Syntax.Tests:** вложенные комментарии `(: (: ... :) :)`, Unicode, обе кавычки `"..."`/`'...'` | `tests/MetaQuery.Syntax.Tests` | `LexerTests: Tokenizes variables, Unicode identifiers, numbers, operators, and delimiters`, `Tokenizes double-quoted and single-quoted strings with escapes`, `Skips nested comments and preserves UTF-16 line and column coordinates` | — (unit-тесты) | Выполнено | — |
| **Syntax.Tests:** `MQ100–MQ103`, `MQ200–MQ202` с точными `Line`/`Column` (UTF-16, с 1) и строгим `EOF` | `tests/MetaQuery.Syntax.Tests` | `LexerTests`, `ParserTests` | `examples/queries/err-mq100-*.mq`..`err-mq202-*.mq` | Выполнено (`2.1A`, `2.3B`) | — |
| **Semantics.Tests:** каждый код `MQ300–MQ309` и `MQ203` (глубина/размер AST) | `tests/MetaQuery.Semantics.Tests`, `tests/MetaQuery.Api.Tests` | `SemanticsTests` (28 тестов), `Api.Tests` (`ExternalParameters_EnforceMQ307AndTreatExplicitNullAsPresent`, `MaxAstDepthExceeded_ReturnsMQ203`) | `examples/queries/unknown-variable.mq`, `examples/queries/err-mq203-*.mq`, `err-mq300-*.mq`..`err-mq309-*.mq` | Выполнено (`2.1B`, `2.2A`, `2.3B`, `feat/w3-qa`) | — |
| **Semantics.Tests:** отсутствие обращений к `IGraphRepository` | `tests/MetaQuery.ArchitectureTests`, `tests/MetaQuery.Semantics.Tests` | `ArchitectureTests.LayerBoundariesArePreserved`, `SemanticsTests` | — (unit-тесты без мока хранилища) | Семантика выполняется без репозитория | — |
| **Execution.Tests:** пустая выборка (0 строк для обычного запроса vs 1 строка для агрегатов) | `tests/MetaQuery.Execution.Tests` | `ExecutionTests.NoMatchingElements_ReturnsColumnsAndNoRows` | `examples/graph.fixture.json` | Покрыта пустая выборка для обычного запроса | 2.1C |
| **Execution.Tests:** `neighbors` по 3 направлениям (`out`, `in`, `any`) | `tests/MetaQuery.Execution.Tests` | `PlanExecutorTests.Neighbors_AllThreeDirections` | `examples/graph.fixture.json` | Запланировано | `2.1C` |
| **Execution.Tests:** `children` / `descendants` (включая цикл в `parentId`) | `tests/MetaQuery.Storage.Tests` | `RepositoryContract.GetChildrenAndDescendants_FilterByType`, `GetDescendants_StopsOnCyclesWithoutReturningRoot`, `GetDescendants_ReturnsDepthLimitError` | `examples/graph.fixture.json`, `examples/tests/cycle.fixture.json` | Проверено в InMemory | 2.1C для PlanExecutor |
| **Execution.Tests:** пакетные вызовы (150 кортежей → 1 вызов, 450 → 3 при `NavigationBatchSize=200`) | `tests/MetaQuery.Execution.Tests` | `PlanExecutorTests.NavigationBatching_GroupsByNavigationBatchSize` | — (генерируемый граф на 150/450 вершин) | Запланировано | `2.1C`, `2.3B` |
| **Execution.Tests:** лимиты `MQ403–MQ406` (`MaxRows`, `MaxSourceRows`, `MaxDescendantDepth`, таймаут, отмена) | `tests/MetaQuery.Execution.Tests`, `tests/MetaQuery.Api.Tests`, `tests/MetaQuery.Cli.Tests` | `ExecutionTests.MaxRows_ReturnsMQ403`, `MaxSourceRows_PropagatesStorageLimit`, `Cancellation_ReturnsMQ406`, `Api.Tests.StorageLimitExceeded_MapsMaxDescendantDepthToMQ404AndOthersToMQ403`, `TimeoutAndCancellation_DistinguishMQ405AndMQ406AndNeverLogRawQuery`, `QueryServiceTests.MaxRowsExceeded_ReturnsMQ403`, `StalledSource_ReturnsMQ405`, `CallerCancellation_ReturnsMQ406` | `examples/graph.fixture.json`, управляемые тестовые репозитории | Покрыты `MQ403`, маппинг `MQ404`, `MQ405` и `MQ406` | `2.1C` (проверка `MaxDescendantDepth` в самом `PlanExecutor`) |
| **Storage.Tests:** единый контрактный набор для `InMemoryGraphRepository` и `MetagraphRepository` (5 методов, `PageLimit`, `StorageError`) | `tests/MetaQuery.Storage.Tests` | `RepositoryContract`, `InMemoryContract` (9 тестов) | `examples/graph.fixture.json`, `examples/tests/cycle.fixture.json` | Контракт выполнен на InMemory | `3.1A`, `3.1B` и `3.1C` для `MetagraphRepository` |
| **Golden.Tests:** все готовые `examples/queries/*.mq` (исключая `drafts/`) имеют `examples/expected/*.json`; сверка `columns`, `rows`, `diagnostics` (`code`, `start`, `end`) и `.params.json` | `tests/MetaQuery.Golden.Tests` | `GoldenTests.PublishedQueryMatchesExpected` (33 кейса: 4 позитивных + 29 негативных `err-mq100..err-mq401`, включая `.params.json` и `start/end: null`), `LoadParameters_ReadsOptionalParamsJsonFile` (всего 34 теста) | `examples/graph.fixture.json`, `examples/queries/*.mq`, `examples/queries/*.params.json`, `examples/expected/*.json` | Выполнено (`2.3B`, `feat/w3-qa`; `err-mq402` в `drafts/negative/`) | `2.1C` (`err-mq402-aggregate-type.mq` и 12+ позитивных примеров ТЛ) |
| **Api.Tests & Cli.Tests:** HTTP `200/400/413/422/503/500`, `Retry-After`, `correlationId`, сверка `/openapi/v1.json` с `docs/api/openapi.json` | `tests/MetaQuery.Api.Tests` | `ApiTests.*` (16 тестов: `200/400/413/422/503/500`, `Retry-After`, `X-Request-Id`, `correlationId`, `/health/*`, `/api/v1/examples`, `wwwroot`, `GeneratedOpenApiSpec_MatchesPinnedSnapshotContract`) | `docs/api/openapi.json` (`DOCS_REVISION`), `examples/graph.fixture.json` | Выполнено на `InMemory` (`2.2A`) | `3.3B` (расширение под `Metagraph` провайдер и телеметрию) |
| **Api.Tests & Cli.Tests:** запуск `mq run` как внешнего процесса | `tests/MetaQuery.Cli.Tests` | `CliTests.*` (15 тестов в `MetaQuery.Cli.Tests`, включая `StudentsCourse_ReturnsTwoRows`, `UnknownVariable_ReturnsMQ300AndFailureExitCode`, `ExternalCourse_WithCliParam_ReturnsTwoRows`, `ExternalCourse_MissingCliParam_ReturnsMQ307WithDeclarationSpan`, `ExternalCourse_WithExtraCliParam_ReturnsMQ307WithoutSpan`, `ExternalCourse_WithNullCliParam_ReturnsZeroRows`) | `examples/graph.fixture.json`, `examples/queries/students-course.mq`, `examples/queries/unknown-variable.mq` | Выполнено (включая сквозные проверки `--param`) | `3.3B` (`--provider metagraph`) |

---

## 2. Детализация задач QA по этапам

### 2.1. Этап 1 (`1.4B`) — Golden-тесты и CLI smoke-тесты

1. **`MetaQuery.Golden.Tests` (`tests/MetaQuery.Golden.Tests/GoldenTests.fs`):**
   - Источник фикстуры: `examples/graph.fixture.json`.
   - Сканирует только верхний уровень `examples/queries/*.mq` (строго не заходит в `examples/queries/drafts/` и вложенные подкаталоги).
   - Для каждого `<name>.mq` проверяет существование `examples/expected/<name>.json` (отсутствие expected-файла — немедленный `FAIL` теста).
   - Прогоняет запрос через `IMetaQueryEngine` и сравнивает:
     - `columns` (точный порядок и имена колонок),
     - `rows` (строки и типы значений),
     - `diagnostics`: `code`, `start` (`line`, `column`), `end` (`line`, `column`) — **без** хрупкого сравнения текстового поля `message`.
   - Обязательные примеры Этапа 1:
     - `students-course.mq` → `2` строки (`s-1` Иванов, `s-4` Кузнецова), диагностик `0`.
     - `unknown-variable.mq` → `0` строк, диагностика `MQ300` со span `2:7–2:9`.

2. **`MetaQuery.Cli.Tests` (`tests/MetaQuery.Cli.Tests/CliTests.fs`):**
   - Запускает `MetaQuery.Cli` как внешний процесс (`dotnet run` или собранный бинарь в `-c Release`):
     - `mq run --file examples/queries/students-course.mq --fixture examples/graph.fixture.json` → `exit code == 0`, валидный JSON в `stdout`, `2` строки результата.
     - `mq run --file examples/queries/unknown-variable.mq --fixture examples/graph.fixture.json` → `exit code == 1`, валидный JSON в `stdout`, диагностика `MQ300` на `2:7–2:9`.

### 2.2. Этап 2 (`2.3B`) — Golden-набор, батчинг и лимиты

1. **Golden-тесты.** QA покрывает `MQ100–MQ103`, `MQ200–MQ203`, `MQ300–MQ309` и `MQ400–MQ402`. В разделе 3 перечислены существующие черновики. Дополнительно нужны `eq` для `MQ202` (вместе с уже подготовленными `group by` и `if/then/else`), пример глубины AST для `MQ203`, десятичная запись для `MQ308` и по одному детерминированному примеру на `MQ400`, `MQ401` и `MQ402`.
   - Пары `.mq` и ожидаемого JSON публикуются после интеграции обработчика в общий движок. Для готовых запросов с параметрами используется JSON-объект в `<имя>.params.json` рядом с `.mq`. Отсутствие файла означает пустой объект.
   - Для `MQ308` проверь отрицательное целое и десятичную запись в golden-наборе. Отрицательное значение, представимое `int`, доходит до семантики. Десятичная запись и переполнение `int` отклоняются при разборе с тем же кодом. Переполнение входит в тесты парсера БЭ1.
2. **Тесты БЭ2 в `MetaQuery.Execution.Tests`.** При `NavigationBatchSize = 200` проверь один вызов `GetRelations` или `GetChildren` на 150 кортежей и три на 450. Для `GetDescendants` проверь один вызов на уникальный корень внутри пачки и использование результата всеми его кортежами. Отдельно проверь ошибки лимитов строк и глубины и поддержку отмены.
3. **Тесты движка.** БЭ3 добавляет недостающие прямые проверки `QueryService` в `MetaQuery.Api.Tests`. Приёмка включает маппинг `MQ403`/`MQ404` и тесты `MQ405`/`MQ406` на управляемом репозитории, уже начатые в `MetaQuery.Cli.Tests`. QA проверяет покрытие и добавляет CLI-регрессию передачи внешнего параметра через `--param`.
4. **API-тесты.** Снимок для сверки берётся из согласованного коммита `docs/plan` по [порядку интеграции второй волны](docs_06_phase_2_tasks_md.md#подготовка-и-порядок-интеграции). Отсутствие снимка останавливает проверку контракта.

### 2.3. Этап 3 (`3.1C`) — Контрактные тесты хранилища `MetagraphRepository`

- Единый набор `RepositoryContract` в `tests/MetaQuery.Storage.Tests` прогоняется для:
  1. `InMemoryGraphRepository` (на `examples/graph.fixture.json` и `examples/tests/cycle.fixture.json`),
  2. `MetagraphRepository` поверх `MetagraphStub` (в CI),
  3. `MetagraphRepository` поверх тестового хранилища ядра (при его доступности).
- Проверяются все 5 методов `IGraphRepository`:
  - `GetElementsByType` (соблюдение `PageLimit`, отсутствие дублей, порядок),
  - `GetElementsByIds` (пакетный запрос, отсутствие несуществующих ID без падения),
  - `GetRelations` (`out`, `in`, `any`, фильтр по `RelationType option`, `PageLimit`),
  - `GetChildren` (пакетно по списку `ElementId`, опциональный фильтр `ElementType`, `PageLimit`),
  - `GetDescendants` (`maxDepth`, защита от циклов `cycle.fixture.json`, отсутствие самого `rootId`),
  - Отказы провайдера (таймаут, HTTP 5xx, невалидный JSON) → `StorageError` (`ProviderUnavailable`, `ProviderTimeout`, `ProviderRejected`, `InvalidProviderResponse`), **запрещена** подмена ошибки на пустой список `[]`.

### 2.4. Этап 4 (`4.1A`, `4.3C`) — Регрессия и приёмка на чистом клоне

1. **`4.1A` (регрессионный отчёт `docs/regression-report.md`):**
   - Выполнить полный прогон:
     - `dotnet build -c Release` (0 предупреждений с `TreatWarningsAsErrors=true`),
     - `dotnet test -c Release` (все 9 тест-проектов),
     - все CLI/API-команды из `README.md`,
     - проверка `/openapi/v1.json` против `docs/api/openapi.json`,
     - проверка чеклиста код-ревью из `docs/05_REPO_AND_QA.md` §5.3.
   - Зафиксировать результаты и найденные дефекты в `docs/regression-report.md`.

2. **`4.3C` (проверка с чистого клона по `docs/05_REPO_AND_QA.md` §5.4):**
   - Клонировать репозиторий в новую пустую директорию.
   - Подготовить согласованный снимок OpenAPI, если он хранится отдельно от ветки кода, и прогнать тесты решения.
   - Выполнить запуск строго по `README.md` (`docker compose up --build --detach --wait` и/или `dotnet run` для CLI).
   - Прогнать все 7 шагов сценария защиты (§5.4):
     1. Поднятие контейнеров и открытие веб-песочницы.
     2. Базовая выборка (`students-course`).
     3. Навигация (`neighbors`, `descendants`) и сортировка (`order by`).
     4. Агрегаты (`count`, `sum`, `max`) и `let` с арифметикой.
     5. Внешняя переменная (`declare variable $course external;`) через `parameters`.
     6. Диагностики в Monaco (`MQ300` и `MQ202`).
     7. `/openapi/v1.json`, переключение провайдера на `Metagraph` / стаб, проверка `docs/regression-report.md`.

---

## 3. Реестр негативных примеров для `2.3B` (`examples/queries/err-*.mq` и `drafts/negative/`)

| Файл | Ожидаемый код | Статус публикации | Проверяемое правило (`04_LANGUAGE_SPEC.md`) |
| :--- | :--- | :--- | :--- |
| `err-mq100-unclosed-string.mq` | `MQ100` | Опубликован в `examples/queries/` | Незакрытая строка (`"Student`) |
| `err-mq101-invalid-char.mq` | `MQ101` | Опубликован в `examples/queries/` | Недопустимый символ `@` в выражении |
| `err-mq102-unclosed-comment.mq` | `MQ102` | Опубликован в `examples/queries/` | Незакрытый вложенный комментарий `(: outer (: inner :)` |
| `err-mq103-invalid-number.mq` | `MQ103` | Опубликован в `examples/queries/` | Переполнение `int64` (`99999999999999999999`) |
| `err-mq200-empty-object.mq` | `MQ200` | Опубликован в `examples/queries/` | Пустой объект `{}` в `return` |
| `err-mq200-non-assoc-comparison.mq` | `MQ200` | Опубликован в `examples/queries/` | Неассоциативное сравнение `$s.Course = 2 = 3` |
| `err-mq200-non-elements-root.mq` | `MQ200` | Опубликован в `examples/queries/` | Первый источник не `elements(...)` (`children($x)`) |
| `err-mq201-unexpected-eof.mq` | `MQ201` | Опубликован в `examples/queries/` | Неожиданный конец файла (отсутствует `return`) |
| `err-mq202-eq-operator.mq` | `MQ202` | Опубликован в `examples/queries/` | Неподдерживаемый оператор `eq` |
| `err-mq202-group-by.mq` | `MQ202` | Опубликован в `examples/queries/` | Неподдерживаемая конструкция `group by` |
| `err-mq202-if-then-else.mq` | `MQ202` | Опубликован в `examples/queries/` | Неподдерживаемая конструкция `if ... then ... else` |
| `err-mq203-ast-depth.mq` | `MQ203` | Опубликован в `examples/queries/` | Превышение глубины AST (`> 64`) |
| `err-mq300-unknown-variable.mq` | `MQ300` | Опубликован в `examples/queries/` | Необъявленная переменная `$c` (`2:7–2:9`) |
| `err-mq301-duplicate-variable.mq` | `MQ301` | Опубликован в `examples/queries/` | Повторное объявление переменной `$s` |
| `err-mq302-unknown-function.mq` | `MQ302` | Опубликован в `examples/queries/` | Вызов неизвестной функции `unknownFn(...)` |
| `err-mq303-wrong-arg-count.mq` | `MQ303` | Опубликован в `examples/queries/` | Неверное число аргументов `contains($p.Name)` |
| `err-mq304-non-element-navigation.mq` | `MQ304` | Опубликован в `examples/queries/` | Аргумент навигации не элемент-переменная (`neighbors($name, out)`) |
| `err-mq305-incompatible-types.mq` | `MQ305` | Опубликован в `examples/queries/` | Несовместимые типы литералов (`"abc" < 5`) |
| `err-mq306-mixed-aggregate.mq` | `MQ306` | Опубликован в `examples/queries/` | Смешение поля кортежа и агрегата в `return` |
| `err-mq307-undeclared-external.mq` | `MQ307` | Опубликован в `examples/queries/` | Внешняя переменная `$course` не передана в `parameters` |
| `err-mq307-extra-parameter.mq` | `MQ307` | Опубликован в `examples/queries/` с `.params.json` | Передан лишний параметр `extra` без объявления `external` (`start`/`end`: `null`) |
| `err-mq308-decimal-limit.mq` | `MQ308` | Опубликован в `examples/queries/` | Десятичный `limit 1.5` |
| `err-mq308-negative-limit.mq` | `MQ308` | Опубликован в `examples/queries/` | Отрицательный `limit -1` |
| `err-mq309-duplicate-key.mq` | `MQ309` | Опубликован в `examples/queries/` | Дубликат ключа `id` в объекте проекции |
| `err-mq309-order-by-aggregate.mq` | `MQ309` | Опубликован в `examples/queries/` | `order by` в агрегатном запросе |
| `err-mq309-return-element.mq` | `MQ309` | Опубликован в `examples/queries/` | Возврат голой переменной элемента `return $s` |
| `err-mq400-non-boolean-filter.mq` | `MQ400` | Опубликован в `examples/queries/` | Небулево условие в `where $s.Course` |
| `err-mq400-non-scalar-param.mq` | `MQ400` | Опубликован в `examples/queries/` с `.params.json` | Нескалярный параметр в `.params.json` (`start`/`end`: `null`) |
| `err-mq401-division-by-zero.mq` | `MQ401` | Опубликован в `examples/queries/` | Деление на ноль (`$s.Course div 0`) |
| `err-mq402-aggregate-type.mq` | `MQ402` | В `drafts/negative/` (ожидает `2.1C`) | Нечисловой аргумент агрегата `sum($s.Name)` |

---

## 4. Команды проверки (после готовности кода)

```bash
# Сборка всего решения без предупреждений
dotnet build MetaQuery.sln -c Release

# Все тесты решения
dotnet test MetaQuery.sln -c Release --no-build

# Проверка форматирования F# (Fantomas, как в CI)
dotnet tool restore
dotnet fantomas check src tests

# Точечный прогон golden- и CLI smoke-тестов
dotnet test tests/MetaQuery.Golden.Tests -c Release
dotnet test tests/MetaQuery.Cli.Tests -c Release

# Точечный прогон контрактных тестов хранилищ (Этап 3)
dotnet test tests/MetaQuery.Storage.Tests -c Release
```
