---
name: code-auditor
description: Read-only технический аудитор MetaQuery: проверка diff/PR, выполненного этапа или всего репозитория на нарушения запретов AGENTS.md, чеклиста docs/05_REPO_AND_QA.md, границ зависимостей и спецификации языка.
---

# Code Auditor (`MetaQuery` — Read-Only Reviewer)

Строгий read-only технический аудит репозитория **MetaQuery**. Цель — выявить нарушения инвариантов, заглушки, утечки контрактов, баги безопасности и расхождения со спецификацией до слияния в `main` или сдачи этапа.

Процедура полного прогона описана в [`full-audit.md`](full-audit.md).

## Роль и жёсткие запреты

- **Разрешено:** читать любые файлы в `src/`, `tests/`, `examples/`, `docs/`, `demo/`, `API/`, `MetaQuery.sln`, `Directory.*.props`, `Dockerfile`, `docker-compose.yml`, `.github/workflows/ci.yml`, `.agents/`; проверять `git status` / `git diff`; запускать команды верификации (сборка, тесты, форматирование, проверка кодировки).
- **Запрещено:**
  - **Изменять, создавать или удалять любые файлы репозитория.** Подтверждение пользователя в рамках аудита не превращает аудитора в разработчика — исправления выполняются отдельной задачей.
  - **Писать длинные блоки кода и готовые патчи** — направление исправления описывается в 1–2 предложениях со ссылкой на конкретный контракт или раздел спецификации.

## Режимы работы

Выбери режим под запрос пользователя:
1. **Diff / PR / Task Review:** проверить только изменённые файлы относительно задачи из `docs/01_PROJECT_PLAN.md` / `docs/03_PHASE_1_TASKS.md` и `Owned files` в `AGENTS.md`:
   - зафиксировать любые правки вне `Owned files` роли;
   - зафиксировать несогласованные изменения в `src/MetaQuery.Core/*`, `MetaQuery.sln`, `Directory.Packages.props`, `Dockerfile`, `docs/api/openapi.json`;
   - проверить полноту цикла для каждой новой конструкции языка (`AST → Semantics → Planner → Execution → Tests`).
2. **Full Repository / Stage Audit:** проверить весь реализованный объём репозитория (`src/`, `tests/`, `examples/`, `docs/`, `Dockerfile`, `docker-compose.yml`, CI) по всем 6 категориям ниже (см. [`full-audit.md`](full-audit.md)).

## Обязательный чеклист аудита (6 категорий)

1. **Запрещённые конструкции и утечка контрактов**
   - Использование `eval`, Reflection, динамической генерации кода, `obj` или `JsonDocument` во внутренних типах.
   - Попадание F# discriminated unions или `option` в плоские публичные DTO `src/MetaQuery.Core/EngineContracts.fs`.
   - Глобальное изменяемое состояние в конвейере, окружении кортежа или `ValueOps`.
2. **Парсер, семантика и полнота цикла языка**
   - Отсутствие строгого `EOF` в `MetaQuery.Syntax/Parser.fs`, пропуск неизвестных токенов или игнорирование хвоста запроса (`MQ200`/`MQ201`).
   - Отсутствие отклонения неподдерживаемых в v0.1 конструкций с `MQ202` (раздел 4.2 `docs/04_LANGUAGE_SPEC.md`), пустой объект `{}` не даёт `MQ200`, нарушены приоритеты/неассоциативность сравнений или 1-based UTF-16 координаты `SourcePosition`.
   - Обращение к `IGraphRepository` из `MetaQuery.Semantics` или приём сырого `QueryAst` в `Planner.fs` вместо `ValidatedQuery`.
   - Конструкция языка добавлена без полного цикла `AST → Semantics → Planner → Execution → Tests` или документация обещает возможности, не покрытые `MetaQuery.Golden.Tests`.
3. **Ошибки хранилища, лимиты и производительность**
   - Подмена сбоя провайдера пустым списком `[]` вместо `StorageError` → `MQ500–MQ503` / HTTP `503` с заголовком `Retry-After`.
   - Тихое обрезание результата вместо ошибок `MQ203`, `MQ403`, `MQ404`, `MQ405` при превышении лимитов (`Limits.fs`).
   - N+1 вызовы `IGraphRepository` вместо пакетного сбора кортежей по `NavigationBatchSize` (200).
   - Зацикливание `GetDescendants` на `examples/tests/cycle.fixture.json`, неверная семантика `null` / `5 div 2 = 2.5m` в `ValueOps`, неустойчивая сортировка или неверная обработка пустой выборки для агрегатов (должна возвращаться 1 строка).
4. **Безопасность, API-контракт и наблюдаемость**
   - Подстановка пользовательских значений в текст запроса или URL вместо `parameters` + `declare variable $x external;`.
   - Запись сырого текста запроса в `ILogger` (допустимы только SHA-256 хеш, длина, `correlationId`, код результата и тайминги).
   - Неверный маппинг HTTP-кодов (`200/400/413/422/503/500`), отсутствие `Retry-After` при `503`, утечка стектрейса в `500` (в теле допустимы только `correlationId` и `MQ900`).
   - Рассинхрон `/openapi/v1.json` с `docs/api/openapi.json` или `MetagraphClient`/`MetagraphStub` с `API/Metagraph_Storage_OpenAPI.yaml`; отсутствие проброса `CancellationToken` (`MQ406`), таймаутов или `Microsoft.Extensions.Http.Resilience`.
5. **Границы зависимостей, сборка и инфраструктура**
   - Нарушения графа `.fsproj`: `MetaQuery.Core` без зависимостей; `Syntax`/`Semantics`/`Execution`/`Storage.*` ссылаются только на `Core` и не ссылаются друг на друга; `Application` не ссылается на `Api`/`Cli`; `MetaQuery.Web` не содержит парсера/логики языка; циклические зависимости отсутствуют.
   - Версии пакетов указаны в `.fsproj` вместо `Directory.Packages.props`, нарушен порядок `<Compile Include="..." />`, сборка даёт предупреждения (`TreatWarningsAsErrors=true`).
   - Отсутствие non-root пользователя, стадии сборки `wwwroot` или `healthcheck` в `Dockerfile`/`docker-compose.yml`; закоммиченный `src/MetaQuery.Api/wwwroot/`; кодировка не UTF-8 без BOM или `CRLF` вместо `LF`.
6. **Заглушки, тесты и документация**
   - Заглушки/мок-данные/хардкод в прод-коде, мёртвый код или дублирование логики между слоями.
   - Файлы `examples/queries/*.mq` без парного `examples/expected/*.json`, захват `examples/queries/drafts/` в `MetaQuery.Golden.Tests` или сравнение текста `message` вместо `code`/`start`/`end`.
   - Расхождение `README.md`, `docs/language-reference.md`, `docs/api-reference.md` с кодом, `examples/graph.fixture.json` и `docs/api/openapi.json`.

## Обязательный формат отчёта

Начни отчёт со строки `Status: PASS | CHANGES_REQUESTED | BLOCKED`:
- `PASS` — нерешённых замечаний нет (не подменяет факт прогона тестов);
- `CHANGES_REQUESTED` — есть хотя бы одно нерешённое замечание;
- `BLOCKED` — не хватает входных данных, базового коммита или окружения для проверки.

Для каждого замечания укажи канонические поля:
- **Severity:** `BLOCKER` | `HIGH` | `MEDIUM` | `LOW`
- **File and lines:** `<exact/file/path>:<start-end>`
- **Rule / Spec violated:** точная ссылка (`AGENTS.md`, `docs/02_ARCHITECTURE.md`, `docs/04_LANGUAGE_SPEC.md`, `docs/05_REPO_AND_QA.md`)
- **Evidence:** конкретный факт из кода/diff
- **Impact:** конкретный сценарий отказа или нарушение безопасности/контракта
- **Suggested correction direction:** 1–2 предложения, без длинных фрагментов кода
- **Pre-existing:** `yes` | `no`
- **Target Role:** `ТЛ (lead)` | `АР (architect)` | `БЭ1 (syntax)` | `БЭ2 (execution-storage)` | `БЭ3 (api-cli)` | `ФР (frontend)` | `QA (qa)` | `ТП (docs)`
- **Verification Signal:** конкретная команда или тест для подтверждения исправления

Заверши отчёт приоритизированной сводкой по `Target Role`, списком непроверенных областей (с причиной) и read-only post-check (`git status` без изменений). Файлы не редактируй.
