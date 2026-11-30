# 1. План проекта MetaQuery

Работа идёт с **30 ноября по 10 декабря**. К утру **11 декабря** проект должен быть полностью собран, отревьюен и проверен на чистой машине.

## 1.1. Команда и роли (8 человек)

| Роль | Зона ответственности |
| :--- | :--- |
| **ТЛ** (тимлид) | каркас решения, CI, fixture и примеры, Docker Compose, логирование/метрики, координация внешних контрактов, код-ревью |
| **АР** (архитектор) | контракты `MetaQuery.Core`, спецификация языка, семантический анализ, планировщик, архитектурный аудит |
| **БЭ1** (бэкендер 1) | `AGENTS.md` и скиллы, `MetaQuery.Syntax` (токены, лексер, парсер FParsec), `ExpressionEvaluator` |
| **БЭ2** (бэкендер 2) | `MetaQuery.Storage.InMemory`, `MetaQuery.Execution` (`PlanExecutor`), адаптер `MetaQuery.Storage.Metagraph` |
| **БЭ3** (бэкендер 3) | OpenAPI-контракт, `MetaQuery.Application` (`QueryService`), `MetaQuery.Cli`, `MetaQuery.Api`, HTTP-клиент к Metagraph API |
| **ФР** (фронтендер) | `MetaQuery.Web` (React + TypeScript + Vite + Monaco Editor) |
| **QA** (тестировщик) | матрица тестов, golden-тесты, контрактные тесты хранилищ, регрессия и финальная проверка |
| **ТП** (техпис) | справочник языка, референс API, руководство разработчика, сценарий демо |

## 1.2. Принцип нумерации и параллелизма

Формат задачи: **`X.YZ`**, где `X` — номер этапа (1–4), `Y` — номер потока (крупной задачи), `Z` — буква исполнителя внутри потока (`A`, `B`, `C`).

Все общие F#-контракты вынесены в `MetaQuery.Core` и фиксируются в первом потоке (`1.1A + 1.1B`). После этого `Syntax`, `Semantics`, `Execution`, `Storage.InMemory`, `Application/CLI` и `Tests` разрабатываются параллельно.

## 1.3. Матрица занятости по этапам

| Роль | Этап 1 (30 ноя – 2 дек) | Этап 2 (3 – 5 дек) | Этап 3 (6 – 8 дек) | Этап 4 (9 – 10 дек) |
| :--- | :--- | :--- | :--- | :--- |
| **ТЛ** | `1.1A`, `1.4A` | `2.2B` | `3.3A` | `4.3B` |
| **АР** | `1.1B`, `1.2B` | `2.1B` | `3.2B` | `4.2D` |
| **БЭ1** | `1.1C`, `1.2A` | `2.1A` | `3.2A` | `4.2A` |
| **БЭ2** | `1.3A` | `2.1C` | `3.1B` | `4.2B` |
| **БЭ3** | `1.3B` | `2.2A` | `3.1A`, `3.3B` | `4.2C` |
| **ФР** | — | `2.3A` | `3.3C` | `4.2E` |
| **QA** | `1.4B` | `2.3B` | `3.1C` | `4.1A`, `4.3C` |
| **ТП** | — | `2.3C` | `3.3D` | `4.3A` |

---

## Этап 1. Фундамент, контракты и сквозной проход (30 ноября – 2 декабря)

**Цель этапа:** зафиксировать `MetaQuery.Core` и OpenAPI-контракт, подготовить правила для ИИ-агентов, собрать демонстрационный fixture и провести сквозной запрос от текста до результата через CLI на `InMemory`.

Подробные описания, зоны владения и промпты — в **`docs/03_PHASE_1_TASKS.md`**.

- **Поток 1.1 — Фундамент и контракты:**
  - `1.1A` (**ТЛ**): каркас `MetaQuery.sln`, `global.json`, `Directory.Build.props`, `Directory.Packages.props`, `.editorconfig`, CI, `MetaQuery.ArchitectureTests`, внешние вопросы (`docs/external-questions.md`).
  - `1.1B` (**АР**): реализация `MetaQuery.Core` (доменная модель, `ValueOps`, диагностика `MQ100–MQ900`, лимиты, AST, `ValidatedQuery`, `LogicalPlan`, `IGraphRepository`, `IMetaQueryEngine`) + unit-тесты `MetaQuery.Core.Tests`.
  - `1.1C` (**БЭ1**): правила для ИИ-агентов (`AGENTS.md`, `CLAUDE.md`, `.antigravity/README.md`, 8 скиллов в `.agents/skills/`).
- **Поток 1.2 — Фронтенд компилятора:**
  - `1.2A` (**БЭ1**): `MetaQuery.Syntax` — полный лексер (включая вложенные комментарии и `MQ100–MQ103`) + парсер FParsec для базового FLWOR (`for elements`, `where`, `return { ... }`) + тесты.
  - `1.2B` (**АР**): `MetaQuery.Semantics` — таблица символов, проверки `MQ300`/`MQ301`, базовый `Planner` (`Source → Filter → Project`) + тесты.
- **Поток 1.3 — Исполнение, хранилище и CLI:**
  - `1.3A` (**БЭ2**): `MetaQuery.Storage.InMemory` (`FixtureLoader` + все 5 операций `IGraphRepository` с защитой от циклов) + базовый `MetaQuery.Execution` (`Environment`, `ExpressionEvaluator`, `PlanExecutor` с пакетной навигацией и лимитами) + контрактные тесты.
  - `1.3B` (**БЭ3**): `docs/api/openapi.json` (снимок контракта v1), `MetaQuery.Application` (`QueryService`, маппинг в плоские DTO) и `MetaQuery.Cli` (`mq run`).
- **Поток 1.4 — Данные и сквозные тесты:**
  - `1.4A` (**ТЛ**): `examples/graph.fixture.json`, `examples/tests/cycle.fixture.json`, 2 готовых примера (`students-course`, `unknown-variable`) с `examples/expected/*.json`, черновики остальных примеров.
  - `1.4B` (**QA**): `docs/testing.md` (матрица тестов), `MetaQuery.Golden.Tests`, `MetaQuery.Cli.Tests`.

**Критерии приёмки Этапа 1:**
1. `dotnet build` и `dotnet test` проходят с 0 предупреждений.
2. `mq run` на `students-course.mq` возвращает 2 строки (`s-1`, `s-4`); на `unknown-variable.mq` — `MQ300` с позицией `2:7–2:9` и кодом возврата `1`.
3. `MetaQuery.Golden.Tests` и `MetaQuery.Cli.Tests` зелёные с чистой сборки.

---

## Этап 2. Полный язык v0.1, REST API, Docker и веб-песочница (3 – 5 декабря)

**Цель этапа:** весь язык v0.1 работает на `InMemory` через CLI, golden-тесты и REST API; веб-песочница подключена к живому API; всё поднимается одной командой `docker compose up`.

- **Поток 2.1 — Полный язык v0.1:**
  - `2.1A` (**БЭ1**): полный парсер по EBNF (`neighbors`, `children`, `descendants`, `let`, `order by`, `limit`/`offset`, `declare variable external`, арифметика, приоритеты `not`/`and`/`or`, отклонение неподдерживаемого с `MQ202`) + полный `ExpressionEvaluator` (`contains`, `dateTime`, арифметика, правила `null`).
  - `2.1B` (**АР**): полный семантический анализ (`MQ300–MQ309`, `MQ203`) и полный `Planner` (все операторы плана).
  - `2.1C` (**БЭ2**): полный `PlanExecutor` (пакетная навигация `Expand`, `Compute`, `Sort` с устойчивостью и `null`, `Aggregate` включая пустую выборку, `Offset`/`Limit`, все лимиты `MQ403–MQ406`).
- **Поток 2.2 — REST API и Docker:**
  - `2.2A` (**БЭ3**): `MetaQuery.Api` (Minimal API: `POST /api/v1/query`, `GET /api/v1/examples`, `/health/live`, `/health/ready`, `/openapi/v1.json`, раздача `wwwroot`, коды `200/400/413/422/503/500`) + `MetaQuery.Api.Tests` (включая сверку с `docs/api/openapi.json`).
  - `2.2B` (**ТЛ**): multi-stage `Dockerfile` (сборка .NET + Vite `wwwroot`, non-root user), `docker-compose.yml` с healthcheck и наполнение 12+ готовых примеров с `expected/*.json`.
- **Поток 2.3 — Песочница, golden-набор и справочник:**
  - `2.3A` (**ФР**): `MetaQuery.Web` (React + TypeScript + Vite + Monaco Editor): редактор с подсветкой маркеров ошибок, список примеров, ввод параметров, таблица результата, работа с `POST /api/v1/query` и `GET /api/v1/examples`.
  - `2.3B` (**QA**): негативные примеры `MQ100–MQ309` и `MQ202`, прогон `MetaQuery.Golden.Tests` на всём наборе, тесты на пакетные вызовы (`NavigationBatchSize`) и лимиты.
  - `2.3C` (**ТП**): написание справочника языка `docs/language-reference.md` по спецификации и готовым примерам.

**Критерии приёмки Этапа 2:**
1. Все 12+ позитивных и все негативные примеры (`MQ100–MQ406`) проходят в `MetaQuery.Golden.Tests`.
2. `docker compose up --build --detach --wait` поднимает API + веб-песочницу, сценарий выполняется в браузере.

---

## Этап 3. Интеграция с Metagraph API, наблюдаемость и адаптация синтаксиса (6 – 8 декабря)

**Цель этапа:** подключение к реальному Metagraph API / SDK (и HTTP-стабу для CI), структурированные логи и метрики OpenTelemetry, адаптация под выданный синтаксис (если отличается от v0.1).

- **Поток 3.1 — Адаптер Metagraph API:**
  - `3.1A` (**БЭ3**): `MetagraphClient` (на базе SDK или OpenAPI ядра, `Microsoft.Extensions.Http.Resilience`, таймауты) + `MetagraphStub` (HTTP-стаб по контракту ядра для CI).
  - `3.1B` (**БЭ2**): `MetagraphRepository` (реализация `IGraphRepository`, пакетные запросы, маппинг ошибок в `StorageError` без подмены на `[]`).
  - `3.1C` (**QA**): прогон общего набора `MetaQuery.Storage.Tests` на `MetagraphRepository` (над стабом и над тестовым хранилищем ядра, если готово).
- **Поток 3.2 — Синхронизация контрактов и синтаксиса:**
  - `3.2A` (**БЭ1**): адаптация `Tokens.fs` и `Parser.fs`, если выданный синтаксис отличается от черновика v0.1 (или доработка краевых случаев парсера и сообщений об ошибках).
  - `3.2B` (**АР**): актуализация `docs/02_ARCHITECTURE.md` и `docs/04_LANGUAGE_SPEC.md` по фактическим ответам команды ядра и интеграционной платформы.
- **Поток 3.3 — Наблюдаемость, полировка UI и документация API:**
  - `3.3A` (**ТЛ**): структурированные логи `ILogger` (хеш и длина запроса, без записи сырого текста), `X-Request-Id` (`correlationId`), OpenTelemetry (трейсы + метрики), интеграция в общий `docker-compose.yml` платформы.
  - `3.3B` (**БЭ3**): полный набор тестов `MetaQuery.Api.Tests` на `503`/`500`/`413`, `Retry-After` и `correlationId`; поддержка `--provider metagraph` в CLI.
  - `3.3C` (**ФР**): полировка песочницы (отображение `timingsMs`, экспорт результата в JSON/CSV, обработка `503`).
  - `3.3D` (**ТП**): `docs/api-reference.md` и раздел «Как подключить MetaQuery» в `README.md`.

**Критерии приёмки Этапа 3:**
1. Один и тот же набор контрактных тестов проходит на `InMemoryGraphRepository` и `MetagraphRepository`.
2. При остановленном хранилище API отдаёт `503` + `MQ500` + `Retry-After`, в логах нет сырых запросов.

---

## Этап 4. Регрессия, документация и релиз (9 – 10 декабря)

**Цель этапа:** заморозка функциональности, устранение дефектов, проверка на чистой машине и подготовка к защите.

- **Поток 4.1 — Полная регрессия:**
  - `4.1A` (**QA**): прогон всех тестов и команд из `README.md`, составление `docs/regression-report.md` с перечнем дефектов.
- **Поток 4.2 — Исправление дефектов и аудит:**
  - `4.2A` (**БЭ1**), `4.2B` (**БЭ2**), `4.2C` (**БЭ3**), `4.2E` (**ФР**): исправление дефектов по своей зоне ответственности.
  - `4.2D` (**АР**): финальный аудит кода по чеклисту `docs/05_REPO_AND_QA.md`.
- **Поток 4.3 — Выпуск и защита:**
  - `4.3A` (**ТП**): финальная вычитка `README.md`, `docs/language-reference.md`, `docs/api-reference.md` и написание `demo/scenario.md`.
  - `4.3B` (**ТЛ**): `demo/defense.md` (распределение ролей на защите, ответы на вопросы по паттернам и ограничениям), релизный тег.
  - `4.3C` (**QA**): чистый клон репозитория в пустую директорию, запуск строго по `README.md`, прогон всех шагов демо.

---

## 1.4. Критический путь и риски

**Критический путь:** `1.1A → 1.1B → (1.2A + 1.2B + 1.3A + 1.3B) → (2.1A + 2.1B + 2.1C + 2.2A) → (3.1A + 3.1B) → 4.1A → 4.3C`.

| Риск | Резервный вариант |
| :--- | :--- |
| Команда ядра не выдала контракт Metagraph API к Этапу 3 | Демо идёт на `InMemoryGraphRepository`; `MetagraphRepository` работает и тестируется против `MetagraphStub`. |
| Выданный синтаксис отличается от v0.1 | Меняются только `Tokens.fs` и `Parser.fs` (`3.2A`), т.к. AST (`Source.Step`) не привязан к конкретной записи пути. |
| Не успеваем весь объём грамматики к концу Этапа 2 | Сокращаем с конца приоритета: `dateTime`/`contains` → `let`/арифметика → параметры → агрегаты → `order by` → навигация → базовый FLWOR. |
| На защите недоступен Docker или сеть | Запасной показ через `mq run` в CLI на `examples/graph.fixture.json` по тем же файлам `.mq`. |