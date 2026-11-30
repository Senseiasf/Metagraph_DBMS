# 4. Структура репозитория

## 4.1. Корень каталога модуля

Структура приведена от корня каталога модуля `metaquery/` (ADR-0005).

- По заданию платформа — один репозиторий с отдельными каталогами модулей. Тогда каталог модуля лежит внутри общего репозитория, а его имя согласуется с командой интеграционной платформы (задача 1.3).
- Если разработка модуля идёт в отдельном репозитории, корень репозитория совпадает с корнем каталога модуля.

Внутри каталога модуля нет ничего, что влияло бы на другие модули:

- `Directory.Build.props` модуля действует только на проекты внутри каталога. Как он соотносится с общим файлом платформы (наследует его или заменяет), выясняется в задаче 1.3: MSBuild берёт ближайший `Directory.Build.props` вверх по дереву и на этом останавливается.
- `.github/workflows/ci.yml` нужен только в отдельном репозитории. В общем репозитории сборка модуля — одна задача общего конвейера.

```text
metaquery/
├── AGENTS.md                        правила для ИИ-агентов
├── CLAUDE.md                        короткая ссылка на AGENTS.md
├── .antigravity/
│   └── README.md                    короткая ссылка на AGENTS.md
├── .agents/
│   └── skills/
│       ├── metaquery-lead/SKILL.md
│       ├── metaquery-architect/SKILL.md
│       ├── metaquery-syntax/SKILL.md
│       ├── metaquery-semantics/SKILL.md
│       ├── metaquery-execution/SKILL.md
│       ├── metaquery-storage/SKILL.md
│       ├── metaquery-api/SKILL.md
│       ├── metaquery-frontend/SKILL.md
│       ├── metaquery-qa/SKILL.md
│       ├── metaquery-docs/SKILL.md
│       └── metaquery-reviewer/SKILL.md
├── .editorconfig
├── .gitattributes
├── .gitignore
├── README.md
├── MetaQuery.sln
├── global.json                      .NET 10 SDK
├── Directory.Build.props            общие свойства проектов модуля
├── Directory.Packages.props         версии пакетов в одном месте
├── Dockerfile
├── docker-compose.yml               сервис metaquery; включается в общий Compose
├── src/
│   ├── MetaQuery.Core/
│   │   ├── Identifiers.fs
│   │   ├── Values.fs
│   │   ├── Domain.fs
│   │   ├── ValueOps.fs
│   │   ├── Results.fs
│   │   ├── Diagnostics.fs
│   │   ├── Limits.fs
│   │   └── MetaQuery.Core.fsproj
│   ├── MetaQuery.Syntax/
│   │   ├── Tokens.fs
│   │   ├── Lexer.fs
│   │   ├── Ast.fs
│   │   ├── Parser.fs
│   │   └── MetaQuery.Syntax.fsproj
│   ├── MetaQuery.Semantics/
│   │   ├── Symbols.fs
│   │   ├── TypedAst.fs
│   │   ├── Validation.fs
│   │   ├── TypeChecker.fs
│   │   └── MetaQuery.Semantics.fsproj
│   ├── MetaQuery.Planner/
│   │   ├── LogicalPlan.fs
│   │   ├── Planner.fs
│   │   └── MetaQuery.Planner.fsproj
│   ├── MetaQuery.Storage.Abstractions/
│   │   ├── Repository.fs
│   │   ├── StorageErrors.fs
│   │   └── MetaQuery.Storage.Abstractions.fsproj
│   ├── MetaQuery.Storage.InMemory/
│   │   ├── FixtureLoader.fs
│   │   ├── InMemoryRepository.fs
│   │   └── MetaQuery.Storage.InMemory.fsproj
│   ├── MetaQuery.Storage.Metagraph/
│   │   ├── MetagraphClient.fs       доступ через SDK или HTTP ядра
│   │   ├── MetagraphDto.fs          из SDK или сгенерированные из OpenAPI
│   │   ├── MetagraphRepository.fs   адаптер к IGraphRepository
│   │   └── MetaQuery.Storage.Metagraph.fsproj
│   ├── MetaQuery.Execution/
│   │   ├── Environment.fs
│   │   ├── ExpressionEvaluator.fs
│   │   ├── PlanExecutor.fs
│   │   └── MetaQuery.Execution.fsproj
│   ├── MetaQuery.Application/
│   │   ├── Engine.fs                IMetaQueryEngine
│   │   ├── QueryService.fs          конвейер
│   │   ├── QueryContracts.fs
│   │   └── MetaQuery.Application.fsproj
│   ├── MetaQuery.Cli/
│   │   ├── Program.fs
│   │   ├── CommandLine.fs
│   │   └── MetaQuery.Cli.fsproj
│   ├── MetaQuery.Api/
│   │   ├── Program.fs               composition root
│   │   ├── Configuration.fs
│   │   ├── ApiDtos.fs
│   │   ├── Endpoints.fs
│   │   ├── Examples.fs
│   │   ├── wwwroot/                 сборка песочницы; исключена из git
│   │   └── MetaQuery.Api.fsproj
│   └── MetaQuery.Web/
│       ├── MetaQuery.Web.fsproj
│       ├── App.fs
│       ├── State.fs
│       ├── ApiClient.fs
│       ├── FakeApiClient.fs
│       ├── MonacoInterop.fs
│       ├── ExamplesView.fs
│       ├── ResultView.fs
│       ├── DiagnosticView.fs
│       ├── index.html
│       ├── package.json
│       └── vite.config.ts
├── tests/
│   ├── MetaQuery.ArchitectureTests/     ссылки между проектами
│   ├── MetaQuery.Core.Tests/
│   ├── MetaQuery.Syntax.Tests/
│   ├── MetaQuery.Semantics.Tests/
│   ├── MetaQuery.Planner.Tests/
│   ├── MetaQuery.Execution.Tests/
│   ├── MetaQuery.Storage.Tests/          общий набор для InMemory и Metagraph на стабе
│   │   ├── RepositoryContract.fs
│   │   ├── InMemoryContract.fs
│   │   ├── MetagraphContract.fs
│   │   └── MetagraphStub.fs
│   ├── MetaQuery.Golden.Tests/           примеры из examples/ и ожидаемые результаты
│   ├── MetaQuery.Api.Tests/
│   ├── MetaQuery.Cli.Tests/
│   └── MetaQuery.Web.E2E/                Playwright; необязательный
├── examples/
│   ├── graph.fixture.json
│   ├── queries/                          готовые примеры *.mq; их запускают golden-тесты
│   │   └── drafts/                       черновики; тестами не запускаются
│   ├── expected/                         <имя>.json: columns и rows или diagnostics
│   └── tests/                            fixture только для тестов (cycle.fixture.json)
├── docs/
│   ├── 00_SOURCE_ANALYSIS.md
│   ├── 01_PROJECT_PLAN.md
│   ├── 02_ARCHITECTURE.md
│   ├── 03_PHASE_1_TASKS_AND_PROMPTS.md
│   ├── 04_REPOSITORY_STRUCTURE.md
│   ├── 05_ACCEPTANCE_AND_REVIEW.md
│   ├── 06_LANGUAGE_SPEC.md
│   ├── 07_EXAMPLES_ANALYSIS.md
│   ├── agents-guide.md
│   ├── testing.md                       матрица тестов: строка → тест → пример
│   ├── external-questions.md            вопросы другим командам и ответы
│   ├── language-reference.md            справочник языка
│   ├── api-reference.md                 референс API
│   ├── adr/
│   │   ├── 0001-stack-and-versions.md
│   │   ├── 0002-storage-access.md
│   │   ├── 0003-validation-and-null.md
│   │   ├── 0004-public-contract.md
│   │   ├── 0005-repository-placement.md
│   │   ├── 0006-syntax-status.md
│   │   └── 0007-test-strategy.md
│   └── api/
│       └── openapi.json                  снимок контракта; сверяется с генерируемым
└── demo/
    ├── scenario.md                      сценарий демонстрации
    └── defense.md                       сценарий защиты: кто что показывает
```

Учебные примеры (архив «ПРИМЕРЫ») в репозиторий не входят; их разбор лежит в `07_EXAMPLES_ANALYSIS.md`. PDF с архитектурой платформы — постановка задачи, он хранится вместе с документацией.

Файлы для агентов:

- `AGENTS.md` — единственный источник правил. Его читают Codex и ZCode (GLM).
- `CLAUDE.md`, `.antigravity/README.md` и файлы для других инструментов содержат только ссылку: «прочитай AGENTS.md и нужный скилл». Какой файл читает каждый инструмент, выясняется в задаче 1.5 по документации инструмента.
- Скиллы правила не повторяют. В скилле написано только про его зону: файлы, команды проверки, типичные ошибки.

## 4.2. Кто какие файлы меняет

Роли перечислены в плане (01_PROJECT_PLAN.md, раздел «Команда»).

| Зона | Кто меняет |
|---|---|
| `MetaQuery.Core`, типы AST, токены, лексер, парсер, `ExpressionEvaluator.fs` | БЭ1 |
| Semantics, Planner | АР |
| `Environment.fs`, `PlanExecutor.fs`, Storage.Abstractions, Storage.InMemory, Storage.Metagraph | БЭ2 |
| Application, Cli, Api | БЭ3 |
| Web | ФР |
| `tests/`, fixture, golden-набор | QA |
| `docs/`, `examples/queries`, скиллы | ТП |
| solution, `Directory.Build.props`, CI, Docker | ТЛ |

- Менять файл вне своей зоны можно только через отдельную задачу.
- Общие контракты (`Core`, `Storage.Abstractions`, `QueryContracts`, `ApiDtos`) меняются по порядку: сначала предложение тому, кто отвечает за файл, затем изменение, затем сообщение всем, кто от контракта зависит.

## 4.3. Порядок проектов и файлов

F# компилирует файлы сверху вниз. Внутри каждого `.fsproj` файлы идут в порядке из дерева выше. Обходить этот порядок через позднее разрешение имён или через общее изменяемое состояние нельзя.

Проекты в решении упорядочены по зависимостям:

```text
Core
├─ Syntax ─── Semantics ─── Planner ──┐
└─ Storage.Abstractions ─┬─ InMemory  │
                         ├─ Metagraph │
                         └────────────┴─ Execution ── Application ─┬─ Cli
                                                                         └─ Api
Web — отдельная цепочка: зависит только от JSON-контракта Api
```

- Ссылок по кругу между проектами нет. Схему проверяет тест `MetaQuery.ArchitectureTests`.
- `MetaQuery.Web.fsproj` входит в solution, чтобы проверять компиляцию. `dotnet build` Fable не запускает; сборка песочницы — отдельная команда `npm run build` в `src/MetaQuery.Web`.

## 4.4. Кодировки и концы строк

- В репозитории UTF-8 без BOM и конец строки LF. Это закреплено в `.gitattributes` (`* text=auto eol=lf`) и `.editorconfig`.
- Причина: команда работает и в WSL, и в Windows. Без общего правила каждый меняет концы строк во всех файлах, а `dotnet format --verify-no-changes` даёт разные результаты на разных системах.
- `.gitignore` исключает `bin/`, `obj/`, `node_modules/`, `.vs/`, `.idea/`, `src/MetaQuery.Api/wwwroot/` и `*:Zone.Identifier` — служебные файлы, которые WSL создаёт рядом с файлами, скопированными из Windows.
