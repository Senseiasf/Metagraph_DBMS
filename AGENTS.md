# AGENTS.md — Правила работы ИИ-агентов в репозитории MetaQuery

Этот файл — единый источник правил для всех ИИ-агентов (Codex, Claude, Antigravity, GLM), работающих над проектом **MetaQuery**.
Перед началом любой задачи обязательно прочитай:

1. `docs/02_ARCHITECTURE.md` — архитектура, контракты `MetaQuery.Core`, лимиты, REST API.

2. `docs/04_LANGUAGE_SPEC.md` — спецификация языка v0.1, EBNF, правила `null`, коды `MQ100–MQ900`.

3. Скилл своей роли в `.agents/skills/<имя>/SKILL.md`.

## 1. Контекст проекта и стек

**MetaQuery** — XQuery-подобный язык запросов к метаграфу и модуль его выполнения в составе многомерно-метаграфовой платформы.

* **Ядро и сервисы:** .NET 10 LTS, F#, FParsec, ASP.NET Core Minimal API, `System.Text.Json`, OpenTelemetry.

* **Веб-песочница:** React, TypeScript, Vite, `@monaco-editor/react`.

* **Тесты:** xUnit, FluentAssertions, `WebApplicationFactory`, golden-тесты.

* **Инфраструктура:** Docker, Docker Compose, GitHub Actions CI.

* **Конвейер запроса:** `Lexer → Parser → AST → Semantics → ValidatedQuery → Planner → LogicalPlan → Executor ⇄ IGraphRepository → QueryResult`.

* **Диагностика:** все ошибки запроса возвращаются как данные (`Diagnostic`: `code`, `severity`, `message`, `start`, `end`; строки и колонки с 1, UTF-16; коды `MQ100–MQ900`).

* **Архитектурные паттерны:** Pipeline (`QueryService`), Interpreter (`PlanExecutor`), Composite (`Expression`, `QueryValue`), Visitor (`SemanticValidator`, `ExpressionEvaluator`), Strategy (`IGraphRepository`, `IApiClient`), Specification (правила `MetaQuery.Semantics`).

## 2. Карта репозитория и границы зависимостей

| Путь | Назначение | 
| ----- | ----- | 
| `MetaQuery.sln`, `global.json`, `Directory.Build.props`, `Directory.Packages.props` | Каркас решения, .NET 10 SDK, `TreatWarningsAsErrors=true`, централизованные версии пакетов | 
| `AGENTS.md`, `CLAUDE.md`, `.antigravity/README.md`, `.agents/skills/*/SKILL.md` | Инструкции и ролевые скиллы для ИИ-агентов | 
| `.editorconfig`, `.gitattributes`, `.gitignore`, `.github/workflows/ci.yml` | Настройки кодировки/форматирования и CI | 
| `Dockerfile`, `docker-compose.yml` | Multi-stage сборка API + `wwwroot` и локальный запуск | 
| `src/MetaQuery.Core/` | Общие контракты: `Identifiers`, `Values`, `Domain`, `ValueOps`, `Results`, `Diagnostics`, `Limits`, `Ast`, `Plan`, `Storage`, `EngineContracts` | 
| `src/MetaQuery.Syntax/` | `Tokens`, `Lexer`, `Parser` (FParsec) | 
| `src/MetaQuery.Semantics/` | `Symbols`, `SemanticValidator`, `Planner` | 
| `src/MetaQuery.Execution/` | `Environment`, `ExpressionEvaluator`, `PlanExecutor` | 
| `src/MetaQuery.Storage.InMemory/` | `FixtureLoader`, `InMemoryRepository` | 
| `src/MetaQuery.Storage.Metagraph/` | `MetagraphClient`, `MetagraphDto`, `MetagraphRepository` (по контракту `API/Metagraph_Storage_OpenAPI.yaml`) | 
| `src/MetaQuery.Application/` | `QueryService` (реализация `IMetaQueryEngine`, маппинг в плоские DTO) | 
| `src/MetaQuery.Cli/` | `CommandLine`, `Program` (утилита `mq run`) | 
| `src/MetaQuery.Api/` | `Configuration`, `Endpoints`, `Examples`, `Program`, `wwwroot/` (gitignored) | 
| `src/MetaQuery.Web/` | Веб-песочница на React + TypeScript + Vite + Monaco | 
| `tests/MetaQuery.ArchitectureTests/` | Автоматическая проверка графа зависимостей `.fsproj` | 
| `tests/MetaQuery.Core.Tests/` | Unit-тесты `ValueOps`, правил `null`, кодов `MQ100–MQ900`, лимитов | 
| `tests/MetaQuery.Syntax.Tests/` | Тесты лексера, парсера, приоритетов, комментариев и позиций ошибок | 
| `tests/MetaQuery.Semantics.Tests/` | Тесты `MQ300–MQ309`, `MQ203` и `Planner` без обращения к хранилищу | 
| `tests/MetaQuery.Execution.Tests/` | Тесты навигации, пустой выборки, агрегатов, батчей и лимитов `MQ403–MQ406` | 
| `tests/MetaQuery.Storage.Tests/` | `RepositoryContract`, `InMemoryContract`, `MetagraphContract`, `MetagraphStub` | 
| `tests/MetaQuery.Golden.Tests/` | Прогон `examples/queries/*.mq` (без `drafts/`) со сверкой против `examples/expected/*.json` | 
| `tests/MetaQuery.Api.Tests/` | Интеграционные тесты HTTP `200/400/413/422/503/500`, `Retry-After`, `correlationId`, OpenAPI | 
| `tests/MetaQuery.Cli.Tests/` | Smoke-тесты запуска `mq run` как внешнего процесса | 
| `examples/` | `graph.fixture.json`, `tests/cycle.fixture.json`, `queries/*.mq`, `queries/drafts/*.mq`, `expected/*.json` | 
| `docs/` | План (`01`), архитектура (`02`), задачи (`03`), спецификация (`04`), QA (`05`), `api/openapi.json`, `external-questions.md`, `testing.md`, `language-reference.md`, `api-reference.md`, `regression-report.md` | 
| `demo/` | `scenario.md`, `defense.md` | 

### Ограничения зависимостей (проверяются `MetaQuery.ArchitectureTests`)

* `MetaQuery.Core` не зависит ни от одного проекта и не использует FParsec, ASP.NET Core, HTTP или файловую систему.

* `MetaQuery.Syntax`, `MetaQuery.Semantics`, `MetaQuery.Execution`, `MetaQuery.Storage.InMemory`, `MetaQuery.Storage.Metagraph` ссылаются **только** на `MetaQuery.Core` и **не ссылаются друг на друга**.

* `MetaQuery.Application` не ссылается на `MetaQuery.Api` и `MetaQuery.Cli`.

* `MetaQuery.Web` общается с `MetaQuery.Api` только по HTTP/JSON и не содержит парсера или логики языка.

* Циклические зависимости между проектами запрещены.

## 3. Роли, скиллы и зоны владения (`Owned files`)

Меняй **ТОЛЬКО** файлы, входящие в `Owned files` твоей роли и текущей задачи. Изменение чужих файлов без явного согласования запрещено.

| Роль | Скилл (`.agents/skills/`) | Owned files | 
| ----- | ----- | ----- | 
| **ТЛ** (тимлид) | `lead/SKILL.md` | `MetaQuery.sln`, `global.json`, `Directory.Build.props`, `Directory.Packages.props`, `.editorconfig`, `.github/workflows/ci.yml`, `Dockerfile`, `docker-compose.yml`, `tests/MetaQuery.ArchitectureTests/*`, `examples/graph.fixture.json`, `examples/tests/cycle.fixture.json`, `examples/queries/*`, `examples/expected/*`, `docs/external-questions.md`, `demo/defense.md` | 
| **АР** (архитектор) | `architect/SKILL.md` | `src/MetaQuery.Core/*`, `tests/MetaQuery.Core.Tests/*`, `src/MetaQuery.Semantics/*`, `tests/MetaQuery.Semantics.Tests/*`, `docs/02_ARCHITECTURE.md`, `docs/04_LANGUAGE_SPEC.md` | 
| **БЭ1** (синтаксис и правила ИИ) | `syntax/SKILL.md` | `AGENTS.md`, `CLAUDE.md`, `.antigravity/README.md`, `.agents/skills/*/SKILL.md`, `src/MetaQuery.Syntax/*`, `tests/MetaQuery.Syntax.Tests/*`, `src/MetaQuery.Execution/ExpressionEvaluator.fs` (совместно с БЭ2 по плану Этапа 2) | 
| **БЭ2** (исполнение и хранилища) | `execution-storage/SKILL.md` | `src/MetaQuery.Storage.InMemory/*`, `src/MetaQuery.Storage.Metagraph/MetagraphRepository.fs`, `src/MetaQuery.Execution/*`, `tests/MetaQuery.Storage.Tests/*` (кроме `MetagraphStub.fs`, зона БЭ3), `tests/MetaQuery.Execution.Tests/*` | 
| **БЭ3** (API, CLI и клиент) | `api-cli/SKILL.md` | `docs/api/openapi.json`, `src/MetaQuery.Application/*`, `src/MetaQuery.Cli/*`, `src/MetaQuery.Api/*`, `src/MetaQuery.Storage.Metagraph/MetagraphClient.fs`, `src/MetaQuery.Storage.Metagraph/MetagraphDto.fs`, `tests/MetaQuery.Api.Tests/*`, `tests/MetaQuery.Storage.Tests/MetagraphStub.fs` | 
| **ФР** (фронтенд) | `frontend/SKILL.md` | `src/MetaQuery.Web/*` | 
| **QA** (тестирование) | `qa/SKILL.md` | `docs/testing.md`, `docs/regression-report.md`, `tests/MetaQuery.Golden.Tests/*`, `tests/MetaQuery.Cli.Tests/*` | 
| **ТП** (техпис) | `docs/SKILL.md` | `README.md`, `docs/language-reference.md`, `docs/api-reference.md`, `demo/scenario.md` | 

Для read-only ревью diff/PR, проверки этапа или полного аудита репозитория используется кросс-ролевой скилл `.agents/skills/code-auditor/SKILL.md` и процедура `.agents/skills/code-auditor/full-audit.md` (только чтение, без правки файлов).

## 4. Строгие запреты и инварианты

Нарушение любого пункта ниже — основание для отклонения PR на код-ревью:

 1. **Никакого `eval`, Reflection и динамической генерации кода.** Внутренние типы не используют `obj` и `JsonDocument`.

 2. **Плоские публичные DTO.** В `src/MetaQuery.Core/EngineContracts.fs` запрещены F# discriminated unions и `option` — только плоские записи (`string`, `int`, `bool`, массивы, `Dictionary`), сериализуемые `System.Text.Json` напрямую.

 3. **Никакого глобального изменяемого состояния.** Конвейер исполнения, окружение кортежа и операции `ValueOps` должны быть чистыми или изолированными в рамках вызова.

 4. **Строгий `EOF` в парсере.** Парсер не имеет права пропускать неизвестные токены или игнорировать хвост запроса (`MQ200`/`MQ201`). Неподдерживаемые в v0.1 конструкции (CRUD/Update, `group by`, вложенные FLWOR, XPath, Cypher/SPARQL и др. по разделу 4.2) отклоняются с `MQ202`.

 5. **Защита от инъекций.** Пользовательские значения передаются только через `parameters` и связываются с `declare variable $x external;`. Склейка данных в текст запроса или URL запрещена.

 6. **Без сырых запросов в логах.** В `ILogger` запрещено логировать текст запроса — допустимы только SHA-256 хеш, длина, `correlationId`, код результата и тайминги.

 7. **Никакой подмены ошибок хранилища на `[]`.** Любой сбой провайдера возвращается как `StorageError` → `MQ500–MQ503` (в API — HTTP `503` с обязательным заголовком `Retry-After`).

 8. **Никакого тихого обрезания по лимитам.** Превышение `MaxQueryChars`, `MaxAstDepth`, `MaxSourceRows`, `MaxRows`, `MaxDescendantDepth`, `ExecutionTimeoutSeconds` возвращает ошибку (`MQ203`, `MQ403`, `MQ404`, `MQ405`), а не урезанный результат.

 9. **Пакетная навигация без N+1.** `PlanExecutor` вызывает `GetElementsByIds`, `GetRelations` и `GetChildren` пачками по `NavigationBatchSize` (200), а не по одному элементу.

10. **Полный цикл для новых конструкций.** Нельзя добавлять конструкцию языка без прохождения всей цепочки `AST → Semantics → Planner → Execution → Tests`. Документация не должна обещать возможности, которых нет в `MetaQuery.Golden.Tests`.

11. **Сборка без предупреждений и единый формат файлов.** Кодировка всех текстовых файлов — **UTF-8 без BOM**, переводы строк — **LF**. `dotnet build` и `dotnet test` должны проходить с **0 предупреждений** (`TreatWarningsAsErrors=true`), соблюдайте порядок файлов компиляции в `.fsproj`.

## 5. Обязательные команды проверки

Перед завершением задачи запускай проверки, относящиеся к твоей зоне, а перед открытием PR — полный прогон:

```
# Сборка, тесты и форматирование (.NET 10)
dotnet restore MetaQuery.sln
dotnet build MetaQuery.sln --configuration Release
dotnet test MetaQuery.sln --configuration Release --no-build
dotnet format MetaQuery.sln --verify-no-changes

# Быстрый прогон CLI на эталонном запросе
dotnet run --project src/MetaQuery.Cli -- run --file examples/queries/students-course.mq --fixture examples/graph.fixture.json

# Сборка веб-песочницы (если затронут src/MetaQuery.Web)
cd src/MetaQuery.Web && npm ci && npm run build && cd ../..

# Проверка Docker-контура (если затронуты Api, Web, Dockerfile или Compose)
docker compose config
docker compose up --build --detach --wait
curl --fail http://localhost:8080/health/ready
curl --fail --header "Content-Type: application/json" \
  --data '{ "query": "for $s in elements(\"Student\") return { name: $s.Name }", "parameters": {} }' \
  http://localhost:8080/api/v1/query
docker compose down

```

## 6. Формат эскалации `BLOCKED`

Если для выполнения задачи не хватает типа, поля или метода в `MetaQuery.Core`, требуется изменить файл вне твоих `Owned files` или обнаружено противоречие между документами — **не обходи ограничение хаками и не правь чужие файлы**. Остановись и выведи сообщение строго в формате:

```
BLOCKED
Задача: <номер и название, например 1.2A>
Причина: <краткое описание блокера>
Требуемый контракт / файл: <путь к файлу и нужный тип/сигнатура>
Владелец зависимости: <роль, например АР / ТЛ / БЭ3>
Предлагаемое изменение: <минимальная правка без лишнего рефакторинга>
Выполнено до блокировки: <список готовых шагов и статус сборок/тестов>

```