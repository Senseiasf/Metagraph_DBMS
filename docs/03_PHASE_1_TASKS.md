# 3. Этап 1: Задачи, зоны владения и промпты (30 ноября – 2 декабря)

## Порядок запуска потоков

1. **Поток 1.1 (фундамент):** `1.1A` (ТЛ) создаёт каркас `MetaQuery.sln` и пушит в `main`. Сразу после этого `1.1B` (АР) заполняет `MetaQuery.Core` и пушит в `main`. Параллельно `1.1C` (БЭ1) делает `AGENTS.md` и скиллы.
2. **Потоки 1.2, 1.3, 1.4 (параллельно):** запускаются сразу после готовности `MetaQuery.Core`, работают в разных проектах и не конфликтуют по файлам.

## Общий блок контекста (вставлять в начало каждого промпта)

```text
Проект MetaQuery — XQuery-подобный язык запросов к метаграфу (.NET 10, F#, xUnit; песочница: React + TS + Vite + Monaco).
Конвейер: Lexer → Parser → AST → Semantics → ValidatedQuery → Planner → LogicalPlan → Executor ⇄ IGraphRepository → QueryResult.
Ошибки возвращаются как данные (Diagnostic: code, severity, message, start, end; строки и колонки с 1).
Перед началом работы прочитай docs/02_ARCHITECTURE.md и docs/04_LANGUAGE_SPEC.md.
ЗАПРЕЩЕНО: eval, Reflection, склейка текста запроса, obj/JsonDocument во внутренних типах, глобальное изменяемое состояние, тихое обрезание результата, пустой список вместо StorageError.
Меняй ТОЛЬКО файлы из своего списка Owned files. Если контракта в MetaQuery.Core не хватает — остановись и опиши BLOCKED.
Сборка должна проходить с 0 предупреждений (TreatWarningsAsErrors).
```

---

## Поток 1.1 — Фундамент и контракты

### Задача 1.1A (ТЛ) — Каркас репозитория, CI и внешние вопросы

**Что нужно сделать человеку:**
1. Создать пустой, но полностью компилируемый каркас решения `MetaQuery.sln` со всеми проектами и файлами-заглушками в правильном порядке F#, настроить единые версии пакетов (`Directory.Packages.props`), `.editorconfig` и GitHub Actions CI.
2. Написать архитектурный тест `MetaQuery.ArchitectureTests`, который автоматически проверяет отсутствие циклов и запрещённых ссылок между проектами.
3. Подготовить `docs/external-questions.md` со списком вопросов команде ядра (Metagraph API/SDK), интеграционной платформе и автору синтаксиса и отправить их в общие чаты.
4. Убедиться, что `dotnet build -c Release` и `dotnet test` проходят с 0 предупреждений, и запушить в `main`, чтобы разблокировать всю команду.

- **Owned files:** `MetaQuery.sln`, `global.json`, `Directory.Build.props`, `Directory.Packages.props`, `.editorconfig`, `.github/workflows/ci.yml`, пустые `.fsproj` всех проектов, `tests/MetaQuery.ArchitectureTests/*`, `docs/external-questions.md`.
- **Не трогать:** реализацию `.fs` файлов внутри `src/`.

**Промпт для ИИ:**
```text
[Вставь общий блок контекста]
Роль: тимлид. Прочитай docs/02_ARCHITECTURE.md (раздел 2.2) и docs/05_REPO_AND_QA.md (раздел 5.1).
Создай каркас решения:
1. global.json (.NET 10 SDK, rollForward: latestFeature), Directory.Build.props (TreatWarningsAsErrors=true, Deterministic=true), Directory.Packages.props (ManagePackageVersionsCentrally=true: FParsec, xUnit, FluentAssertions, Microsoft.AspNetCore.OpenApi, Microsoft.Extensions.Http.Resilience, OpenTelemetry).
2. MetaQuery.sln и .fsproj для всех проектов из docs/05_REPO_AND_QA.md с пустыми файлами-заглушками (одна строка-комментарий) в правильном порядке компиляции F#.
3. tests/MetaQuery.ArchitectureTests — тест проверяет граф ссылок .fsproj: нет циклов; Core ни от кого не зависит; Syntax, Semantics, Execution, Storage.InMemory, Storage.Metagraph не ссылаются друг на друга; Application не ссылается на Api/Cli.
4. .editorconfig (UTF-8 без BOM, LF) и .github/workflows/ci.yml (restore, build Release, test, format --verify-no-changes).
5. docs/external-questions.md — краткий список вопросов команде ядра (модель метаграфа, вложенность, операции, лимиты, OpenAPI/SDK), интеграционной платформе (каталог, Compose, Gateway) и автору синтаксиса.
Проверка: dotnet build MetaQuery.sln -c Release и dotnet test MetaQuery.sln -c Release --no-build.
```

### Задача 1.1B (АР) — Контракты `MetaQuery.Core` и unit-тесты

**Что нужно сделать человеку:**
1. Заполнить проект `MetaQuery.Core` всеми общими типами из `docs/02_ARCHITECTURE.md`: доменная модель, операции `ValueOps` (сравнения, арифметика, правила `null`), диагностика `MQ100–MQ900`, лимиты, AST, `ValidatedQuery`, `LogicalPlan`, интерфейс `IGraphRepository` и плоские DTO для `IMetaQueryEngine`.
2. Особо проверить, что в `EngineContracts.fs` нет F# discriminated unions и `option` (только плоские типы для `System.Text.Json`), а в `ValueOps.fs` корректно работают `null` и `5 div 2 = 2.5m`.
3. Покрыть `ValueOps`, коды диагностики и лимиты unit-тестами в `MetaQuery.Core.Tests` и влить в `main` — после этого все бэкендеры смогут писать свои модули параллельно.

- **Owned files:** `src/MetaQuery.Core/*`, `tests/MetaQuery.Core.Tests/*`.
- **Не трогать:** другие проекты в `src/`.

**Промпт для ИИ:**
```text
[Вставь общий блок контекста]
Роль: архитектор. Прочитай docs/02_ARCHITECTURE.md (раздел 2.3–2.5) и docs/04_LANGUAGE_SPEC.md (разделы 4.4, 4.6, 4.9, 4.10).
Реализуй MetaQuery.Core целиком (общий контракт для всей команды):
1. Identifiers.fs, Values.fs, Domain.fs — типы точно по docs/02_ARCHITECTURE.md.
2. ValueOps.fs — чистые функции без исключений:
   - tryCompare (int64 → decimal, NullValue — наибольшее значение);
   - tryCompareOrder (<, <=, >, >=; любой NullValue → Ok false, несовместимые типы → Error);
   - tryArithmetic (+, -, *, div, mod; Integer div Integer → DecimalValue; деление на 0 и NullValue → Error).
3. Results.fs, Diagnostics.fs (все константы MQ100–MQ900 + классификатор кодов), Limits.fs (валидация > 0 и дефолты из 2.5).
4. Ast.fs, Plan.fs (QueryAst, ValidatedQuery, LogicalPlan, PlanOperator).
5. Storage.fs (StorageError, StorageResult<'T>, IGraphRepository с 5 методами и XML-документацией).
6. EngineContracts.fs (IMetaQueryEngine и плоские DTO QueryRequestDto, QueryResponseDto, DiagnosticDto, PositionDto, TimingsDto БЕЗ F# DU и option).
7. tests/MetaQuery.Core.Tests — тесты на все пары типов в ValueOps, все правила null, 5 div 2 = 2.5m, деление на 0, все коды MQ100–MQ900, лимиты.
Проверка: dotnet test tests/MetaQuery.Core.Tests -c Release.
```

### Задача 1.1C (БЭ1) — Правила для ИИ (`AGENTS.md` и скиллы)

**Что нужно сделать человеку:**
1. Написать `AGENTS.md` в корне репозитория с картой проектов, зонами владения файлами, запретами и командами проверки.
2. Создать 8 коротких файлов-скиллов в `.agents/skills/<имя>/SKILL.md` (по одному на каждую зону) и короткие файлы-ссылки `CLAUDE.md` и `.antigravity/README.md`.
3. Проверить, что в файлах нет упоминаний чужих стеков (Go, Gin, PostgreSQL, Telegram) и все указанные пути соответствуют `docs/05_REPO_AND_QA.md`.

- **Owned files:** `AGENTS.md`, `CLAUDE.md`, `.antigravity/README.md`, `.agents/skills/*/SKILL.md`.

**Промпт для ИИ:**
```text
[Вставь общий блок контекста]
Роль: бэкендер БЭ1. Прочитай docs/01_PROJECT_PLAN.md и docs/05_REPO_AND_QA.md.
Создай краткие и конкретные правила для ИИ-агентов (Codex, Claude, Antigravity, GLM):
1. AGENTS.md — карта репозитория, роли, owned files, запреты (no eval/obj/silent-truncate), обязательные команды проверки, формат BLOCKED.
2. 8 скиллов в .agents/skills/<имя>/SKILL.md: lead, architect, syntax, execution-storage, api-cli, frontend, qa, docs. В каждом — только пути файлов зоны, команды проверки и типичные ошибки зоны (без дублирования AGENTS.md).
3. CLAUDE.md и .antigravity/README.md — по 3–5 строк со ссылкой на AGENTS.md.
Не переноси ничего из чужих проектов (Go/Gin/Postgres/Telegram).
```

---

## Поток 1.2 — Фронтенд компилятора (`Syntax` и `Semantics`)

### Задача 1.2A (БЭ1) — Полный лексер и базовый парсер FParsec

**Что нужно сделать человеку:**
1. Реализовать в `MetaQuery.Syntax` полноценный лексер по разделу 4.3 спецификации: все ключевые слова, переменные, Unicode-идентификаторы, строки в обоих видах кавычек, числа, вложенные комментарии `(: ... :)` и лексические ошибки `MQ100–MQ103` с точными координатами.
2. Написать базовый парсер на FParsec для сквозного запроса (`for $v in elements("T") where $v.Prop = literal return { key: $v.Prop }`) со строгой проверкой `EOF` в конце.
3. Покрыть лексер и парсер тестами в `MetaQuery.Syntax.Tests`, проверяя как успешный AST, так и точные номера строк и колонок при ошибках.

- **Owned files:** `src/MetaQuery.Syntax/*`, `tests/MetaQuery.Syntax.Tests/*`.

**Промпт для ИИ:**
```text
[Вставь общий блок контекста]
Роль: бэкендер БЭ1. Прочитай docs/04_LANGUAGE_SPEC.md (разделы 4.3–4.5, 4.10) и src/MetaQuery.Core/Ast.fs.
Реализуй MetaQuery.Syntax:
1. Tokens.fs и Lexer.fs — полная токенизация по разделу 4.3: все ключевые слова, $var, Unicode-идентификаторы, строки "..." и '...' с escapes, int64 и decimal, операторы, разделители, вложенные комментарии (: ... :). Ошибки MQ100–MQ103 с точными Line/Column (с 1, UTF-16).
2. Parser.fs на FParsec — разбор базового сквозного запроса (for $v in elements("T"), where $v.Prop = literal, return { key: $v.Prop, ... }) в QueryAst из Core с точными SourceSpan. Строгий EOF в конце; неизвестные токены не пропускать (MQ200/MQ201).
3. tests/MetaQuery.Syntax.Tests — тесты на лексер (включая вложенные комментарии, обе кавычки, MQ100–MQ103 с позициями) и на разбор students-course.mq + ошибки хвоста.
Проверка: dotnet test tests/MetaQuery.Syntax.Tests -c Release.
```

### Задача 1.2B (АР) — Базовая семантика и планировщик

**Что нужно сделать человеку:**
1. Реализовать таблицу символов (`Symbols.fs`) и базовый семантический валидатор (`SemanticValidator.fs`) в виде отдельных независимых правил (паттерн Specification) с проверками `MQ300`, `MQ301` и `MQ200`.
2. Написать базовый `Planner.fs`, который принимает только `ValidatedQuery` и строит `LogicalPlan` из трёх операторов: `Source`, `Filter`, `Project`.
3. Добавить тесты в `MetaQuery.Semantics.Tests` на успешный сквозной запрос и на `unknown-variable` (`MQ300` на строке 2, колонки 7–9).

- **Owned files:** `src/MetaQuery.Semantics/*`, `tests/MetaQuery.Semantics.Tests/*`.

**Промпт для ИИ:**
```text
[Вставь общий блок контекста]
Роль: архитектор. Прочитай docs/02_ARCHITECTURE.md (раздел 2.3) и docs/04_LANGUAGE_SPEC.md (разделы 4.9–4.10).
Реализуй MetaQuery.Semantics (включая Planner):
1. Symbols.fs — таблица символов (ElementVar / ScalarVar).
2. SemanticValidator.fs — набор независимых правил (паттерн Specification). На Этапе 1 обязательно: MQ300 (неизвестная переменная с точным SourceSpan), MQ301 (повторное объявление), MQ200 (первый источник не elements). Возвращает Result<ValidatedQuery, Diagnostic list>.
3. Planner.fs — принимает только ValidatedQuery, строит LogicalPlan (на Этапе 1: Source, Filter, Project).
4. tests/MetaQuery.Semantics.Tests — тесты на students-course (успех + план Source → Filter → Project) и unknown-variable (MQ300 на строке 2, колонки 7–9).
Проверка: dotnet test tests/MetaQuery.Semantics.Tests -c Release.
```

---

## Поток 1.3 — Исполнение, InMemory-хранилище и CLI

### Задача 1.3A (БЭ2) — Полный `Storage.InMemory` и базовый `Execution`

**Что нужно сделать человеку:**
1. Реализовать загрузчик fixture (`FixtureLoader.fs`) и полноценный `InMemoryRepository.fs` со всеми 5 методами `IGraphRepository` (соблюдение `PageLimit`, порядок fixture, BFS с защитой от циклов для `GetDescendants`).
2. Реализовать базовый конвейер исполнения в `MetaQuery.Execution`: окружение кортежа, вычисление базовых выражений (`Literal`, `Variable`, `Property`, `=`/`!=` через `Core.ValueOps`) и `PlanExecutor` для `Source`, `Filter`, `Project` с проверкой `CancellationToken` и `MaxRows`.
3. Написать общий набор контрактных тестов (`RepositoryContract.fs` + `InMemoryContract.fs`) и тесты исполнителя (`MetaQuery.Execution.Tests`).

- **Owned files:** `src/MetaQuery.Storage.InMemory/*`, `src/MetaQuery.Execution/*`, `tests/MetaQuery.Storage.Tests/*`, `tests/MetaQuery.Execution.Tests/*`.

**Промпт для ИИ:**
```text
[Вставь общий блок контекста]
Роль: бэкендер БЭ2. Прочитай docs/02_ARCHITECTURE.md (2.3, 2.5) и docs/04_LANGUAGE_SPEC.md (4.6, 4.12).
1. MetaQuery.Storage.InMemory:
   - FixtureLoader.fs — загрузка JSON-формата из раздела 4.12 в GraphSnapshot (ошибка при дубле ID или неизвестном типе свойства).
   - InMemoryRepository.fs — ВСЕ 5 операций IGraphRepository: соблюдение PageLimit, порядок fixture, GetDescendants через BFS с visited-множеством и maxDepth (защита от циклов, без самого rootId).
2. MetaQuery.Execution:
   - Environment.fs — неизменяемое окружение кортежа.
   - ExpressionEvaluator.fs — Literal, Variable, Property (включая Id/Type, отсутствующее свойство → NullValue), Binary Equal/NotEqual через Core.ValueOps.
   - PlanExecutor.fs — Source, Filter, Project с потоковым выполнением, проверкой CancellationToken, лимитом MaxRows (MQ403) и пробросом StorageError без подмены на пустой список.
3. Тесты:
   - tests/MetaQuery.Storage.Tests/RepositoryContract.fs + InMemoryContract.fs — общий контрактный набор для всех 5 операций, лимитов и cycle.fixture.json.
   - tests/MetaQuery.Execution.Tests — выполнение Source → Filter → Project, пустая выборка, NullValue, отмена.
Проверка: dotnet test tests/MetaQuery.Storage.Tests tests/MetaQuery.Execution.Tests -c Release.
```

### Задача 1.3B (БЭ3) — OpenAPI-снимок, `QueryService` и CLI

**Что нужно сделать человеку:**
1. Зафиксировать контракт HTTP API в `docs/api/openapi.json` (OpenAPI 3.1) по таблице из `docs/02_ARCHITECTURE.md`.
2. Соединить все слои конвейера (`Lexer → Parser → SemanticValidator → Planner → PlanExecutor`) в `MetaQuery.Application/QueryService.fs` (реализация `IMetaQueryEngine`), настроить маппинг результатов и ошибок в плоские DTO.
3. Реализовать консольную утилиту `MetaQuery.Cli` (`mq run --file ... --fixture ...`) и проверить на живом запуске, что `students-course.mq` печатает 2 строки с кодом выхода `0`, а `unknown-variable.mq` — диагностику `MQ300` с кодом выхода `1`.

- **Owned files:** `docs/api/openapi.json`, `src/MetaQuery.Application/*`, `src/MetaQuery.Cli/*`.

**Промпт для ИИ:**
```text
[Вставь общий блок контекста]
Роль: бэкендер БЭ3. Прочитай docs/02_ARCHITECTURE.md (2.3, 2.4).
1. docs/api/openapi.json — OpenAPI 3.1 для POST /api/v1/query (200, 400, 413, 422, 503, 500), GET /api/v1/examples, GET /health/live, GET /health/ready, GET /openapi/v1.json.
2. MetaQuery.Application/QueryService.fs — реализация IMetaQueryEngine: связывает Lexer → Parser → SemanticValidator → Planner → PlanExecutor. Любая диагностика останавливает конвейер; StorageError → MQ500–MQ503; необработанное исключение → MQ900 с логированием через ILogger. Конвертация QueryResult/Diagnostic в плоские DTO из Core.
3. MetaQuery.Cli — CommandLine.fs (--file | --query, --fixture, --param k=v) и Program.fs (собирает InMemoryRepository, вызывает IMetaQueryEngine, печатает JSON ответа; exit code 0 при ok=true, 1 при ошибках).
Проверка:
dotnet run --project src/MetaQuery.Cli -- run --file examples/queries/students-course.mq --fixture examples/graph.fixture.json
```

---

## Поток 1.4 — Данные и сквозные тесты

### Задача 1.4A (ТЛ) — Fixture и примеры запросов

**Что нужно сделать человеку:**
1. Создать демонстрационный набор данных `examples/graph.fixture.json` (кафедры, студенты, дисциплины, компьютеры, процессоры, модернизации и связи между ними) и тестовый файл `examples/tests/cycle.fixture.json` с циклом в `parentId`.
2. Подготовить 2 готовых примера Этапа 1 (`students-course.mq` и `unknown-variable.mq`) вместе с ожидаемыми JSON-ответами в `examples/expected/`.
3. Сохранить черновики остальных 6 примеров из спецификации в `examples/queries/drafts/` (без `expected`, чтобы golden-тесты их пока не запускали).

- **Owned files:** `examples/graph.fixture.json`, `examples/tests/cycle.fixture.json`, `examples/queries/*.mq`, `examples/queries/drafts/*.mq`, `examples/expected/*.json`.

**Промпт для ИИ:**
```text
[Вставь общий блок контекста]
Роль: тимлид. Прочитай docs/04_LANGUAGE_SPEC.md (разделы 4.11–4.12).
Создай демонстрационные данные и примеры (UTF-8 без BOM, LF):
1. examples/graph.fixture.json — 2 кафедры (ИУ5, ИУ9), 6 студентов (у s-5 нет Rating), 3 дисциплины (CS101, MA101, DB101), связи ENROLLED_IN, 3 компьютера, 2 процессора, связи USES_PROCESSOR, 3 модернизации (Upgrade внутри Computer).
2. examples/tests/cycle.fixture.json — 3 элемента с циклом в parentId.
3. Готовые примеры этапа 1:
   - examples/queries/students-course.mq + examples/expected/students-course.json (s-1 Иванов, s-4 Кузнецова);
   - examples/queries/unknown-variable.mq ($c.Course во 2-й строке) + examples/expected/unknown-variable.json (MQ300, 2:7–2:9).
4. Черновики остальных 6 примеров из раздела 4.11 в examples/queries/drafts/ (пока без expected).
```

### Задача 1.4B (QA) — План тестов и golden/smoke-тесты

**Что нужно сделать человеку:**
1. Оформить таблицу покрытия в `docs/testing.md`: какая строка матрицы из `docs/05_REPO_AND_QA.md` каким тест-проектом и файлом примера проверяется.
2. Написать автоматический golden-тест (`MetaQuery.Golden.Tests`), который прогоняет все готовые `.mq` из `examples/queries/` через `IMetaQueryEngine` и сверяет результат с `examples/expected/`.
3. Написать smoke-тест (`MetaQuery.Cli.Tests`), который запускает `mq run` как внешний процесс на `students-course.mq` и `unknown-variable.mq` и проверяет код возврата и JSON-вывод.

- **Owned files:** `docs/testing.md`, `tests/MetaQuery.Golden.Tests/*`, `tests/MetaQuery.Cli.Tests/*`.

**Промпт для ИИ:**
```text
[Вставь общий блок контекста]
Роль: QA. Прочитай docs/04_LANGUAGE_SPEC.md (разделы 4.9–4.11) и docs/05_REPO_AND_QA.md (раздел 5.2).
1. docs/testing.md — таблица «строка матрицы из 5.2 → тест-проект → имя теста → файл примера».
2. tests/MetaQuery.Golden.Tests/GoldenTests.fs — прогоняет все *.mq из examples/queries/ (не заходя в drafts/) через IMetaQueryEngine на graph.fixture.json и сверяет columns, rows и diagnostics (code, start, end; без сравнения текста сообщения).
3. tests/MetaQuery.Cli.Tests/SmokeTests.fs — запуск CLI как процесса на students-course (exit 0, 2 строки) и unknown-variable (exit 1, MQ300 на 2:7–2:9).
Проверка: dotnet test tests/MetaQuery.Golden.Tests tests/MetaQuery.Cli.Tests -c Release.
```