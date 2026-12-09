# 5. Структура репозитория, тестирование и приёмка

## 5.1. Дерево каталога модуля (`metaquery/`)

```text
metaquery/
├── AGENTS.md / CLAUDE.md / .antigravity/README.md
├── .agents/skills/
│   └── {lead, architect, syntax, execution-storage, api-cli, frontend, qa, docs}/SKILL.md
├── .editorconfig / .gitattributes / .gitignore
├── README.md
├── MetaQuery.sln / global.json / Directory.Build.props / Directory.Packages.props
├── Dockerfile / docker-compose.yml
├── src/
│   ├── MetaQuery.Core/               # Identifiers, Values, Domain, ValueOps, Results, Diagnostics, Limits, Ast, Plan, Storage, EngineContracts
│   ├── MetaQuery.Syntax/             # Tokens, Lexer, Parser (FParsec)
│   ├── MetaQuery.Semantics/          # Symbols, SemanticValidator, Planner
│   ├── MetaQuery.Execution/          # Environment, ExpressionEvaluator, PlanExecutor
│   ├── MetaQuery.Storage.InMemory/   # FixtureLoader, InMemoryRepository
│   ├── MetaQuery.Storage.Metagraph/  # MetagraphClient, MetagraphDto, MetagraphRepository
│   ├── MetaQuery.Application/        # QueryService (IMetaQueryEngine)
│   ├── MetaQuery.Cli/                # CommandLine, Program (mq)
│   ├── MetaQuery.Api/                # Configuration, Endpoints, Examples, Program, wwwroot/ (gitignored)
│   └── MetaQuery.Web/                # React + TS + Vite + @monaco-editor/react
├── tests/
│   ├── MetaQuery.ArchitectureTests/
│   ├── MetaQuery.Core.Tests/
│   ├── MetaQuery.Syntax.Tests/
│   ├── MetaQuery.Semantics.Tests/
│   ├── MetaQuery.Execution.Tests/
│   ├── MetaQuery.Storage.Tests/      # RepositoryContract, InMemoryContract, MetagraphContract, MetagraphStub
│   ├── MetaQuery.Golden.Tests/
│   ├── MetaQuery.Api.Tests/
│   └── MetaQuery.Cli.Tests/
├── examples/
│   ├── graph.fixture.json
│   ├── tests/cycle.fixture.json
│   ├── queries/                      # готовые *.mq (запускаются golden-тестами)
│   │   └── drafts/                   # черновики (не запускаются golden-тестами)
│   └── expected/                     # <имя>.json
├── docs/
│   ├── 01_PROJECT_PLAN.md
│   ├── 02_ARCHITECTURE.md
│   ├── 03_PHASE_1_TASKS.md
│   ├── 04_LANGUAGE_SPEC.md
│   ├── 05_REPO_AND_QA.md
│   ├── external-questions.md
│   ├── testing.md
│   ├── language-reference.md
│   ├── api-reference.md
│   ├── regression-report.md
│   └── api/openapi.json
└── demo/
    ├── scenario.md
    └── defense.md
```

Кодировка всех файлов: **UTF-8 без BOM**, переводы строк **LF** (`* text=auto eol=lf` в `.gitattributes`).

## 5.2. Матрица тестирования

- **ArchitectureTests:** нет циклов, `Core` без зависимостей, слои `Syntax`/`Semantics`/`Execution`/`Storage.*` не ссылаются друг на друга.
- **Core.Tests:** все пары типов в `ValueOps`, правила `null` (`null = null`, `null < 5`, сортировка), `5 div 2 = 2.5`, деление на 0, все коды `MQ100–MQ900`, валидация лимитов.
- **Syntax.Tests:** все источники, `let`, приоритеты (`not $a = $b`), вложенные комментарии `(: :)`, Unicode, обе кавычки, `MQ100–MQ103`, `MQ200–MQ202` с точными позициями `Line`/`Column`.
- **Semantics.Tests:** каждый код `MQ300–MQ309`, `MQ203`; отсутствие обращений к хранилищу.
- **Execution.Tests:** пустая выборка (0 строк vs 1 строка для агрегатов), `neighbors` по 3 направлениям, `children`/`descendants` (включая `cycle.fixture.json`), пакетные вызовы (150 кортежей → 1 вызов, 450 → 3 при `NavigationBatchSize=200`), лимиты `MQ403–MQ406`.
- **Storage.Tests:** один контрактный набор для `InMemoryGraphRepository` и `MetagraphRepository` (над `MetagraphStub`, а затем над тестовым хранилищем ядра): все 5 методов, `PageLimit`, отказ → `StorageError`.
- **Golden.Tests:** каждый `examples/queries/*.mq` обязан иметь `examples/expected/*.json`; сравниваются `columns`, `rows`, `diagnostics` (`code`, `start`, `end`).
- **Api.Tests & Cli.Tests:** HTTP `200/400/413/422/503/500`, `Retry-After`, `correlationId`, сверка `/openapi/v1.json` с `docs/api/openapi.json`, запуск `mq run` как процесса.

## 5.3. Чеклист код-ревью (блокирующие замечания)

PR отклоняется, если:
1. Парсер пропускает неизвестные токены или игнорирует хвост запроса (нет строгого `EOF`).
2. Используются `eval`, Reflection, генерация кода, `obj`/`JsonDocument` во внутренних типах.
3. Пользовательские параметры подставляются в текст запроса или URL.
4. Недоступное хранилище подменяется пустым `[]` вместо `StorageError` → `MQ5xx` / `HTTP 503`.
5. Превышение лимита молча обрезает результат вместо `MQ403`/`MQ404`.
6. Новая конструкция добавлена без полного цикла: AST → семантика → план → исполнитель → тест.
7. Документация обещает возможность, которой нет в `MetaQuery.Golden.Tests`.

## 5.4. Сценарий демонстрации на защите

1. Запуск одной командой `docker compose up --build --detach --wait`, открытие веб-песочницы.
2. Базовая выборка с `where` и объектной проекцией (`students-course`).
3. Переход по связям (`neighbors`) и вложенность (`descendants`) с сортировкой (`order by`).
4. Агрегаты (`count`, `sum`, `max`) и `let` с арифметикой.
5. Запрос с внешней переменной (`declare variable $course external;`) — типизированный параметр вместо небезопасной склейки строк.
6. Демонстрация диагностики: `unknown-variable` (`MQ300` с подсветкой в Monaco) и `group by` (`MQ202`).
7. Показ `/openapi/v1.json`, переключение провайдера на `Metagraph` (или стаб), отчёт `docs/regression-report.md` и таблица 6 паттернов.