# План тестирования и матрица покрытия MetaQuery (QA)

Документ сопоставляет каждую строку матрицы тестирования из [docs/05_REPO_AND_QA.md](05_REPO_AND_QA.md) (раздел 5.2) с целевым тест-проектом, конкретными тестами, файлами фикстур/примеров, командами проверки и текущим статусом готовности.

Матрица отражает покрытие первой волны. В колонке «Оставшаяся работа» указаны этапы, которые дополняют текущее покрытие.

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
| **Syntax.Tests:** все источники (`elements`, `neighbors`, `children`, `descendants`) и `let` | `tests/MetaQuery.Syntax.Tests` | `ParserTests.Parses students-course query into expected QueryAst` | `examples/queries/students-course.mq`, `examples/queries/drafts/*.mq` | Покрыт базовый запрос с elements | 2.1A |
| **Syntax.Tests:** приоритеты операторов (`not $a = $b`, неассоциативность сравнений `a = b = c`) | `tests/MetaQuery.Syntax.Tests` | `ParserTests.Rejects chained non-associative comparison with MQ200` | `examples/queries/drafts/negative/mq200-non-assoc-comparison.mq` | Проверена неассоциативность сравнений | 2.1A |
| **Syntax.Tests:** вложенные комментарии `(: (: ... :) :)`, Unicode, обе кавычки `"..."`/`'...'` | `tests/MetaQuery.Syntax.Tests` | `LexerTests: Tokenizes variables, Unicode identifiers, numbers, operators, and delimiters`, `Tokenizes double-quoted and single-quoted strings with escapes`, `Skips nested comments and preserves UTF-16 line and column coordinates` | — (unit-тесты) | Выполнено | — |
| **Syntax.Tests:** `MQ100–MQ103`, `MQ200–MQ202` с точными `Line`/`Column` (UTF-16, с 1) и строгим `EOF` | `tests/MetaQuery.Syntax.Tests` | `LexerTests`, `ParserTests` | `examples/queries/drafts/negative/mq100-*.mq`..`mq202-*.mq` | Покрыты лексические ошибки и ошибки базового парсера | 2.1A |
| **Semantics.Tests:** каждый код `MQ300–MQ309` и `MQ203` (глубина/размер AST) | `tests/MetaQuery.Semantics.Tests` | `SemanticsTests.UnknownVariable_ReportsSpanOfVariableOnly`, `DuplicateForBinding_ReportsSecondDeclaration`, `RootNavigation_ReportsInvalidFirstSource` | `examples/queries/unknown-variable.mq`, `examples/queries/drafts/negative/mq300-*.mq`..`mq309-*.mq` | Покрыты MQ300, MQ301 и MQ200 | 2.1B |
| **Semantics.Tests:** отсутствие обращений к `IGraphRepository` | `tests/MetaQuery.ArchitectureTests`, `tests/MetaQuery.Semantics.Tests` | `ArchitectureTests.LayerBoundariesArePreserved`, `SemanticsTests` | — (unit-тесты без мока хранилища) | Семантика выполняется без репозитория | — |
| **Execution.Tests:** пустая выборка (0 строк для обычного запроса vs 1 строка для агрегатов) | `tests/MetaQuery.Execution.Tests` | `ExecutionTests.NoMatchingElements_ReturnsColumnsAndNoRows` | `examples/graph.fixture.json` | Покрыта пустая выборка для обычного запроса | 2.1C |
| **Execution.Tests:** `neighbors` по 3 направлениям (`out`, `in`, `any`) | `tests/MetaQuery.Execution.Tests` | `PlanExecutorTests.Neighbors_AllThreeDirections` | `examples/graph.fixture.json` | Запланировано | `2.1C` |
| **Execution.Tests:** `children` / `descendants` (включая цикл в `parentId`) | `tests/MetaQuery.Storage.Tests` | `RepositoryContract.GetChildrenAndDescendants_FilterByType`, `GetDescendants_StopsOnCyclesWithoutReturningRoot`, `GetDescendants_ReturnsDepthLimitError` | `examples/graph.fixture.json`, `examples/tests/cycle.fixture.json` | Проверено в InMemory | 2.1C для PlanExecutor |
| **Execution.Tests:** пакетные вызовы (150 кортежей → 1 вызов, 450 → 3 при `NavigationBatchSize=200`) | `tests/MetaQuery.Execution.Tests` | `PlanExecutorTests.NavigationBatching_GroupsByNavigationBatchSize` | — (генерируемый граф на 150/450 вершин) | Запланировано | `2.1C`, `2.3B` |
| **Execution.Tests:** лимиты `MQ403–MQ406` (`MaxRows`, `MaxSourceRows`, `MaxDescendantDepth`, таймаут, отмена) | `tests/MetaQuery.Execution.Tests`, `tests/MetaQuery.Cli.Tests` | `ExecutionTests.MaxRows_ReturnsMQ403`, `MaxSourceRows_PropagatesStorageLimit`, `Cancellation_ReturnsMQ406`, `QueryServiceTests.StalledSource_ReturnsMQ405` | `examples/graph.fixture.json`, тестовый репозиторий | Покрыты лимиты строк, таймаут и отмена | 2.1C для лимита глубины в PlanExecutor |
| **Storage.Tests:** единый контрактный набор для `InMemoryGraphRepository` и `MetagraphRepository` (5 методов, `PageLimit`, `StorageError`) | `tests/MetaQuery.Storage.Tests` | `RepositoryContract`, `InMemoryContract` | `examples/graph.fixture.json`, `examples/tests/cycle.fixture.json` | Контракт выполнен на InMemory | 3.1A, 3.1B и 3.1C для Metagraph |
| **Golden.Tests:** все готовые `examples/queries/*.mq` (исключая `drafts/`) имеют `examples/expected/*.json`; сверка `columns`, `rows`, `diagnostics` (`code`, `start`, `end`) | `tests/MetaQuery.Golden.Tests` | `GoldenTests.PublishedQueryMatchesExpected` | `examples/graph.fixture.json`, `examples/queries/*.mq`, `examples/expected/*.json` | Выполнено для опубликованных запросов | — |
| **Api.Tests & Cli.Tests:** HTTP `200/400/413/422/503/500`, `Retry-After`, `correlationId`, сверка `/openapi/v1.json` с `docs/api/openapi.json` | `tests/MetaQuery.Api.Tests` | `QueryEndpointsTests.*`, `OpenApiContractTests.RuntimeSpec_MatchesSavedSnapshot` | `docs/api/openapi.json`, `examples/graph.fixture.json` | Запланировано | `2.2A`, `3.3B` |
| **Api.Tests & Cli.Tests:** запуск `mq run` как внешнего процесса | `tests/MetaQuery.Cli.Tests` | `CliTests.StudentsCourse_ReturnsTwoRows`, `UnknownVariable_ReturnsMQ300AndFailureExitCode` | `examples/graph.fixture.json`, `examples/queries/students-course.mq`, `examples/queries/unknown-variable.mq` | Выполнено | — |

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

## 3. Реестр негативных примеров для `2.3B` (`examples/queries/drafts/negative/`)

| Файл | Ожидаемый код | Проверяемое правило (`04_LANGUAGE_SPEC.md`) |
| :--- | :--- | :--- |
| `mq100-unclosed-string.mq` | `MQ100` | Незакрытая строка (`"Student`) |
| `mq101-invalid-char.mq` | `MQ101` | Недопустимый символ `@` в выражении |
| `mq102-unclosed-comment.mq` | `MQ102` | Незакрытый вложенный комментарий `(: outer (: inner :)` |
| `mq103-invalid-number.mq` | `MQ103` | Переполнение `int64` (`99999999999999999999`) |
| `mq200-empty-object.mq` | `MQ200` | Пустой объект `{}` в `return` |
| `mq200-non-assoc-comparison.mq` | `MQ200` | Неассоциативное сравнение `$s.Course = 2 = 3` |
| `mq200-non-elements-root.mq` | `MQ200` | Первый источник не `elements(...)` (`children($x)`) |
| `mq201-unexpected-eof.mq` | `MQ201` | Неожиданный конец файла (отсутствует `return`) |
| `mq202-group-by.mq` | `MQ202` | Неподдерживаемая конструкция `group by` |
| `mq202-if-then-else.mq` | `MQ202` | Неподдерживаемая конструкция `if ... then ... else` |
| `mq300-unknown-variable.mq` | `MQ300` | Необъявленная переменная `$c` (`2:7–2:9`) |
| `mq301-duplicate-variable.mq` | `MQ301` | Повторное объявление переменной `$s` |
| `mq302-unknown-function.mq` | `MQ302` | Вызов неизвестной функции `unknownFn(...)` |
| `mq303-wrong-arg-count.mq` | `MQ303` | Неверное число аргументов `contains($p.Name)` |
| `mq304-non-element-navigation.mq` | `MQ304` | Аргумент навигации не элемент-переменная (`neighbors($name, out)`) |
| `mq305-incompatible-types.mq` | `MQ305` | Несовместимые типы литералов (`"abc" < 5`) |
| `mq306-mixed-aggregate.mq` | `MQ306` | Смешение поля кортежа и агрегата в `return` |
| `mq307-undeclared-external.mq` | `MQ307` | Внешняя переменная `$course` не передана в `parameters` |
| `mq308-negative-limit.mq` | `MQ308` | Отрицательный `limit -1` разбирается для диагностики и отклоняется семантикой (§4.4/§4.9) |
| `mq309-duplicate-key.mq` | `MQ309` | Дубликат ключа `id` в объекте проекции |
| `mq309-return-element.mq` | `MQ309` | Возврат голой переменной элемента `return $s` |
| `mq309-order-by-aggregate.mq` | `MQ309` | `order by` в агрегатном запросе |

---

## 4. Команды проверки (после готовности кода)

```bash
# Сборка всего решения без предупреждений
dotnet build -c Release

# Все тесты решения
dotnet test -c Release

# Точечный прогон golden- и CLI smoke-тестов
dotnet test tests/MetaQuery.Golden.Tests -c Release
dotnet test tests/MetaQuery.Cli.Tests -c Release

# Точечный прогон контрактных тестов хранилищ (Этап 3)
dotnet test tests/MetaQuery.Storage.Tests -c Release
```
