---
name: frontend
description: Зона ФР: веб-песочница MetaQuery.Web на React, TypeScript, Vite и Monaco Editor.
---

# Скилл роли: ФР (фронтенд)

## Пути файлов зоны (`Owned files`)

- `src/MetaQuery.Web/*`

## Команды проверки

```bash
cd src/MetaQuery.Web && npm ci && npm run build && cd ../..
```

## Типичные ошибки зоны

- Дублирование парсера или семантической валидации в TypeScript вместо отображения диагностик от `POST /api/v1/query`.
- Сдвиг подсветки ошибок в `@monaco-editor/react` из-за путаницы с 1-based UTF-16 координатами `start`/`end`.
- Подстановка значений параметров напрямую в строку запроса вместо передачи объекта `parameters`.
- Отсутствие явной обработки статусов `413`, `422`, `503`, `500` и пустой таблицы результатов (0 строк при `200`).
- Попытка закоммитить собранный бандл `src/MetaQuery.Api/wwwroot/` (каталог в `.gitignore`, собирается в CI/Docker).
