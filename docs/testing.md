# План тестирования и матрица покрытия MetaQuery (QA)

Документ сопоставляет каждую строку матрицы тестирования из [docs/05_REPO_AND_QA.md](05_REPO_AND_QA.md) (раздел 5.2) с целевым тест-проектом, конкретными тестами, файлами фикстур/примеров, командами проверки и текущим статусом готовности.

> **Важно:** На момент создания документа в репозитории присутствуют только спецификации на ветке `docs/plan`; решение `MetaQuery.sln`, проекты `src/` и `tests/` (`1.1A–1.3B`), а также `examples/graph.fixture.json` (`1.4A`) ещё не реализованы. Ниже зафиксированы целевой план покрытия и точные зависимости для разблокировки задач QA (`1.4B`, `2.3B`, `3.1C`, `4.1A`, `4.3C`).

---

## 1. Таблица покрытия матрицы тестирования (по разделу 5.2)

| Строка матрицы (`05_REPO_AND_QA.md` §5.2) | Тест-проект | Имя теста / набора | Файл примера / фикстуры | Статус | Блокер |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **ArchitectureTests:** нет циклов зависимостей `.fsproj` | `tests/MetaQuery.ArchitectureTests` | `ProjectReferences_HaveNoCycles` | `*.fsproj` | Запланировано | `1.1A` |
| **ArchitectureTests:** `MetaQuery.Core` без внешних/слоевых зависимостей | `tests/MetaQuery.ArchitectureTests` | `Core_HasNoProjectDependencies_AndNoForbiddenPackages` | `src/MetaQuery.Core/MetaQuery.Core.fsproj` | Запланировано | `1.1A` |
| **ArchitectureTests:** `Syntax`/`Semantics`/`Execution`/`Storage.*` не ссылаются друг на друга | `tests/MetaQuery.ArchitectureTests` | `PipelineAndStorageLayers_DoNotReferenceEachOther` | `src/MetaQuery.*/MetaQuery.*.fsproj` | Запланировано | `1.1A` |
| **Core.Tests:** все пары типов в `ValueOps` (`tryCompare`, `tryCompareOrder`, `tryArithmetic`) | `tests/MetaQuery.Core.Tests` | `ValueOpsTests.Compare_AllTypePairs`, `ValueOpsTests.Arithmetic_AllNumericPairs` | — (unit-тесты) | Запланировано | `1.1A`, `1.1B` |
| **Core.Tests:** правила `null` (`null = null`, `null != 5`, `null < 5` → `false`, сортировка `null` наибольший) | `tests/MetaQuery.Core.Tests` | `ValueOpsTests.NullSemantics_EqualityOrderingAndSorting` | — (unit-тесты) | Запланировано | `1.1A`, `1.1B` |
| **Core.Tests:** `5 div 2 = 2.5m` (`Integer div Integer -> Decimal`) и деление на `0` | `tests/MetaQuery.Core.Tests` | `ValueOpsTests.Divide_IntegersYieldDecimal`, `ValueOpsTests.Divide_ByZeroReturnsError` | — (unit-тесты) | Запланировано | `1.1A`, `1.1B` |
| **Core.Tests:** все коды диагностики `MQ100–MQ900` и классификатор | `tests/MetaQuery.Core.Tests` | `DiagnosticsTests.AllCodes_AreDefinedAndClassified` | — (unit-тесты) | Запланировано | `1.1A`, `1.1B` |
| **Core.Tests:** валидация `Limits` (`> 0` и значения по умолчанию из §2.5) | `tests/MetaQuery.Core.Tests` | `LimitsTests.DefaultsAndPositiveValidation` | — (unit-тесты) | Запланировано | `1.1A`, `1.1B` |
| **Syntax.Tests:** все источники (`elements`, `neighbors`, `children`, `descendants`) и `let` | `tests/MetaQuery.Syntax.Tests` | `ParserTests.AllSourcesAndLetClause_ParseToAst` | `examples/queries/students-course.mq`, `examples/queries/drafts/*.mq` | Запланировано | `1.1A`, `1.1B`, `1.2A`, `2.1A` |
| **Syntax.Tests:** приоритеты операторов (`not $a = $b`, неассоциативность сравнений `a = b = c`) | `tests/MetaQuery.Syntax.Tests` | `ParserTests.OperatorPrecedence_And_NonAssociativeComparison` | `examples/queries/drafts/negative/mq200-non-assoc-comparison.mq` | Запланировано | `1.1A`, `1.2A`, `2.1A` |
| **Syntax.Tests:** вложенные комментарии `(: (: ... :) :)`, Unicode, обе кавычки `"..."`/`'...'` | `tests/MetaQuery.Syntax.Tests` | `LexerTests.NestedComments_UnicodeIdentifiers_BothQuotes` | — (unit-тесты) | Запланировано | `1.1A`, `1.2A` |
| **Syntax.Tests:** `MQ100–MQ103`, `MQ200–MQ202` с точными `Line`/`Column` (UTF-16, с 1) и строгим `EOF` | `tests/MetaQuery.Syntax.Tests` | `LexerTests.LexicalErrors_ExactSpan`, `ParserTests.SyntaxErrors_And_TrailingTokens_RejectWithStrictEof` | `examples/queries/drafts/negative/mq100-*.mq`..`mq202-*.mq` | Запланировано | `1.1A`, `1.2A`, `2.1A` |
| **Semantics.Tests:** каждый код `MQ300–MQ309` и `MQ203` (глубина/размер AST) | `tests/MetaQuery.Semantics.Tests` | `SemanticValidatorTests.AllRules_MQ300ToMQ309_And_MQ203` | `examples/queries/unknown-variable.mq`, `examples/queries/drafts/negative/mq300-*.mq`..`mq309-*.mq` | Запланировано | `1.1A`, `1.1B`, `1.2B`, `2.1B` |
| **Semantics.Tests:** отсутствие обращений к `IGraphRepository` | `tests/MetaQuery.Semantics.Tests` | `SemanticValidatorTests.DoesNotTouchGraphRepository` | — (unit-тесты без мока хранилища) | Запланировано | `1.1A`, `1.2B` |
| **Execution.Tests:** пустая выборка (0 строк для обычного запроса vs 1 строка для агрегатов) | `tests/MetaQuery.Execution.Tests` | `PlanExecutorTests.EmptyInput_ReturnsZeroRows_ForProjection_AndOneRow_ForAggregates` | `examples/graph.fixture.json` | Запланировано | `1.1A`, `1.3A`, `2.1C` |
| **Execution.Tests:** `neighbors` по 3 направлениям (`out`, `in`, `any`) | `tests/MetaQuery.Execution.Tests` | `PlanExecutorTests.Neighbors_AllThreeDirections` | `examples/graph.fixture.json` | Запланировано | `1.1A`, `2.1C` |
| **Execution.Tests:** `children` / `descendants` (включая цикл в `parentId`) | `tests/MetaQuery.Execution.Tests` | `PlanExecutorTests.ChildrenAndDescendants_HandleCyclesWithoutInfiniteLoop` | `examples/graph.fixture.json`, `examples/tests/cycle.fixture.json` | Запланировано | `1.1A`, `1.3A`, `1.4A`, `2.1C` |
| **Execution.Tests:** пакетные вызовы (150 кортежей → 1 вызов, 450 → 3 при `NavigationBatchSize=200`) | `tests/MetaQuery.Execution.Tests` | `PlanExecutorTests.NavigationBatching_GroupsByNavigationBatchSize` | — (генерируемый граф на 150/450 вершин) | Запланировано | `1.1A`, `2.1C`, `2.3B` |
| **Execution.Tests:** лимиты `MQ403–MQ406` (`MaxRows`, `MaxSourceRows`, `MaxDescendantDepth`, таймаут, отмена) | `tests/MetaQuery.Execution.Tests` | `PlanExecutorTests.LimitsAndCancellation_ReturnMQ403ToMQ406` | `examples/tests/cycle.fixture.json` | Запланировано | `1.1A`, `1.3A`, `2.1C`, `2.3B` |
| **Storage.Tests:** единый контрактный набор для `InMemoryGraphRepository` и `MetagraphRepository` (5 методов, `PageLimit`, `StorageError`) | `tests/MetaQuery.Storage.Tests` | `RepositoryContract`, `InMemoryContractTests`, `MetagraphContractTests` (над `MetagraphStub` и тестовым хранилищем ядра) | `examples/graph.fixture.json`, `examples/tests/cycle.fixture.json` | Запланировано | `1.1A`, `1.3A`, `1.4A`, `3.1A`, `3.1B`, `3.1C` |
| **Golden.Tests:** все готовые `examples/queries/*.mq` (исключая `drafts/`) имеют `examples/expected/*.json`; сверка `columns`, `rows`, `diagnostics` (`code`, `start`, `end`) | `tests/MetaQuery.Golden.Tests` | `GoldenTests.AllPublishedQueries_MatchExpectedJson` | `examples/graph.fixture.json`, `examples/queries/*.mq`, `examples/expected/*.json` | Запланировано | `1.1A`, `1.1B`, `1.3B`, `1.4A`, `1.4B` |
| **Api.Tests & Cli.Tests:** HTTP `200/400/413/422/503/500`, `Retry-After`, `correlationId`, сверка `/openapi/v1.json` с `docs/api/openapi.json` | `tests/MetaQuery.Api.Tests` | `QueryEndpointsTests.*`, `OpenApiContractTests.RuntimeSpec_MatchesSavedSnapshot` | `docs/api/openapi.json`, `examples/graph.fixture.json` | Запланировано | `1.1A`, `1.3B`, `2.2A`, `3.3B` |
| **Api.Tests & Cli.Tests:** запуск `mq run` как внешнего процесса | `tests/MetaQuery.Cli.Tests` | `SmokeTests.CliRun_StudentsCourse_ExitsZeroWithTwoRows`, `SmokeTests.CliRun_UnknownVariable_ExitsOneWithMQ300` | `examples/graph.fixture.json`, `examples/queries/students-course.mq`, `examples/queries/unknown-variable.mq` | Запланировано | `1.1A`, `1.3B`, `1.4A`, `1.4B` |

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

2. **`MetaQuery.Cli.Tests` (`tests/MetaQuery.Cli.Tests/SmokeTests.fs`):**
   - Запускает `MetaQuery.Cli` как внешний процесс (`dotnet run` или собранный бинарь в `-c Release`):
     - `mq run --file examples/queries/students-course.mq --fixture examples/graph.fixture.json` → `exit code == 0`, валидный JSON в `stdout`, `2` строки результата.
     - `mq run --file examples/queries/unknown-variable.mq --fixture examples/graph.fixture.json` → `exit code == 1`, валидный JSON в `stdout`, диагностика `MQ300` на `2:7–2:9`.

### 2.2. Этап 2 (`2.3B`) — Полный golden-набор, негативные примеры, батчинг и лимиты

1. **Негативные примеры (`examples/queries/drafts/negative/`):**
   - Подготовлены черновики запросов для кодов `MQ100–MQ103`, `MQ200–MQ202`, `MQ300–MQ309` (см. раздел 3 ниже).
   - **Порядок перевода в `examples/queries/`:** после готовности `2.1A` + `2.1B` и фиксации формата `EngineContracts.fs` (`1.1B`) / `openapi.json` (`1.3B`) негативные файлы переносятся из `drafts/negative/` в `examples/queries/` с соответствующими `examples/expected/*.json`.
   - **Пограничный случай для `MQ308` (`limit -1`):** по EBNF в `docs/04_LANGUAGE_SPEC.md` §4.4 `limit-clause = "limit", integer-literal;`, а по §4.9 `MQ308` проверяет «`limit`/`offset` отрицательные или не целые». При реализации `2.1A`/`2.1B` необходимо убедиться, что парсер принимает знаковое/десятичное выражение после `limit`/`offset` для передачи в семантику (`MQ308`), либо уточнить в спецификации, когда возвращается `MQ200` vs `MQ308`.

2. **Тесты пакетной навигации и лимитов (`MetaQuery.Execution.Tests`):**
   - Подсчёт числа вызовов `IGraphRepository.GetRelations` / `GetChildren` при `NavigationBatchSize = 200`:
     - `150` входных кортежей → ровно `1` вызов порта;
     - `450` входных кортежей → ровно `3` вызова порта (`200 + 200 + 50`).
   - Лимиты:
     - `MaxQueryChars` / `MaxAstDepth` → `MQ203`;
     - `MaxSourceRows` / `MaxRows` → `MQ403` (запрещено тихо обрезать результат!);
     - `MaxDescendantDepth` → `MQ404`;
     - `ExecutionTimeoutSeconds` → `MQ405`;
     - `CancellationToken` (отмена) → `MQ406`.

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
| `mq308-negative-limit.mq` | `MQ308` | Отрицательный `limit -1` (требует согласования парсера по §4.4/§4.9) |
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

# Точечный прогон golden- и CLI smoke-тестов (Этап 1 и 2)
dotnet test tests/MetaQuery.Golden.Tests tests/MetaQuery.Cli.Tests -c Release

# Точечный прогон контрактных тестов хранилищ (Этап 3)
dotnet test tests/MetaQuery.Storage.Tests -c Release
```
