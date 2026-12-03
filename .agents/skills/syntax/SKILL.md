---
name: syntax
description: Зона БЭ1: правила для ИИ-агентов, лексер, парсер FParsec (MetaQuery.Syntax) и ExpressionEvaluator.
---

# Скилл роли: БЭ1 (синтаксис и правила ИИ)

## Пути файлов зоны (`Owned files`)

- `AGENTS.md`, `CLAUDE.md`, `.antigravity/README.md`, `.agents/skills/*/SKILL.md`
- `src/MetaQuery.Syntax/*`
- `tests/MetaQuery.Syntax.Tests/*`
- `src/MetaQuery.Execution/ExpressionEvaluator.fs` (на Этапе 2 по задаче `2.1A` совместно с БЭ2)

## Команды проверки

```bash
dotnet test tests/MetaQuery.Syntax.Tests --configuration Release
dotnet test tests/MetaQuery.Execution.Tests --configuration Release
dotnet format MetaQuery.sln --verify-no-changes
```

## Типичные ошибки зоны

- Отсутствие строгого `eof` в конце парсера: хвост запроса игнорируется вместо ошибки `MQ200`/`MQ201`.
- Пропуск неизвестных токенов вместо лексической/синтаксической диагностики (`MQ101`/`MQ200`).
- Поломка вложенных комментариев `(: (: ... :) :)` или отсутствие `MQ102` на незакрытый комментарий.
- Неверные координаты `SourcePosition`: `Line` и `Column` должны начинаться с `1` и считаться в UTF-16.
- Нарушение приоритетов операторов (`or → and → not → сравнения → + - → * div mod → унарный - → .`) и неассоциативности сравнений (`a = b = c` → `MQ200`).
- Разрешение пустого объекта `{}` (должно давать `MQ200`) или неподдерживаемых конструкций XQuery/Cypher вместо `MQ202`.
