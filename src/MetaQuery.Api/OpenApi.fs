namespace MetaQuery.Api

open System
open System.Collections.Generic
open System.Net.Http
open System.Text.Json.Nodes
open System.Threading
open System.Threading.Tasks
open MetaQuery.Application
open Microsoft.AspNetCore.OpenApi
open Microsoft.OpenApi

/// Completes the document generated from the endpoints so that `GET /openapi/v1.json` publishes
/// the pinned REST contract (`openapi.snapshot.json` in the API test project). The endpoint code remains the source of
/// the structure (paths, operations, response codes, schema properties); this module adds what
/// the contract states on top of it. Tests compare the published document with the snapshot.
[<RequireQualifiedAccess>]
module OpenApiContract =
    // ---- texts of the contract snapshot ----
    let private infoDescription =
        "REST API модуля MetaQuery (v0.1) для выполнения XQuery-подобных запросов к метаграфу, получения демонстрационных примеров и проверки готовности сервиса."

    // Tag name, description.
    let private tagDescriptions =
        [
            "Query", "Выполнение запросов MetaQuery"
            "Examples", "Примеры запросов для веб-песочницы"
            "System", "Пробы доступности и спецификация OpenAPI"
        ]

    // OperationId, summary, description.
    let private operationText =
        [
            "executeQuery",
            "Выполнить запрос MetaQuery",
            "Принимает текст запроса на языке MetaQuery v0.1 и словарь типизированных внешних параметров (`declare variable $x external;`). Максимальный размер тела запроса — 65 536 байт (`MaxRequestBodyBytes`), максимальная длина запроса — 20 000 символов (`MaxQueryChars`), максимум параметров — 32 (`MaxParameters`)."
            "getExamples",
            "Получить список примеров запросов",
            "Возвращает набор демонстрационных запросов с предзаполненными параметрами для веб-песочницы."
            "getLiveness",
            "Проверка живости процесса",
            "Подтверждает, что HTTP-процесс MetaQuery запущен и отвечает на запросы."
            "getReadiness",
            "Проверка готовности сервиса и хранилища",
            "Выполняет лёгкую проверку доступности `IGraphRepository`."
            "getOpenApiSpec",
            "Получить спецификацию OpenAPI 3.1",
            "Возвращает машиночитаемую спецификацию MetaQuery REST API в формате OpenAPI 3.1 JSON."
        ]

    // OperationId, status, description.
    let private responseText =
        [
            "executeQuery", "200", "Запрос выполнен (в том числе при 0 найденных строк)."
            "executeQuery", "400", "Невалидный JSON или нарушена схема тела запроса."
            "executeQuery", "413", "Размер тела запроса превышает допустимый лимит `MaxRequestBodyBytes` (65 536 байт)."
            "executeQuery",
            "422",
            "Лексическая (`MQ100–MQ103`), синтаксическая (`MQ200–MQ203`), семантическая (`MQ300–MQ309`) ошибка или ошибка выполнения (`MQ400–MQ406`)."
            "executeQuery",
            "503",
            "Хранилище графа недоступно или превысило таймаут (`MQ500–MQ503`). Обязателен заголовок `Retry-After`."
            "executeQuery",
            "500",
            "Внутренняя необработанная ошибка (`MQ900`). В теле возвращается только `correlationId`."
            "getExamples", "200", "Список сохранённых примеров запросов."
            "getExamples", "500", "Внутренняя ошибка при чтении списка примеров."
            "getLiveness", "200", "Процесс запущен."
            "getReadiness", "200", "Сервис и хранилище готовы к обработке запросов."
            "getReadiness", "503", "Хранилище недоступно."
            "getOpenApiSpec", "200", "Документ OpenAPI 3.1."
        ]

    let private requestParameterDescription =
        "Необязательный клиентский идентификатор корреляции запроса."

    // Header name, description.
    let private headerDescriptions =
        [
            "X-Request-Id", "Идентификатор корреляции запроса (`correlationId`)."
            "Retry-After", "Время ожидания перед повторным запросом в секундах."
        ]

    // Schema name, description.
    let private schemaDescriptions =
        [
            "ScalarValue",
            "Атомарное значение параметра или свойства (`string`, `integer`, `decimal`, `boolean`, `dateTime` в ISO 8601 или `null`)."
            "QueryCellValue",
            "Значение ячейки таблицы результата: атомарное значение или вложенный объект (`ObjectProjection`)."
        ]

    // Schema name, property name, description.
    let private propertyDescriptions =
        [
            "QueryRequestDto", "query", "Текст запроса на языке MetaQuery v0.1."
            "QueryRequestDto",
            "parameters",
            "Словарь внешних параметров, объявленных через `declare variable $x external;` (не более 32 записей)."
            "PositionDto", "line", "Номер строки (нумерация с 1)."
            "PositionDto", "column", "Номер колонки в кодовых единицах UTF-16 (нумерация с 1)."
            "DiagnosticDto", "code", "Код диагностики MetaQuery (`MQ100–MQ900`)."
            "DiagnosticDto", "severity", "Уровень серьёзности диагностики."
            "DiagnosticDto", "message", "Человекочитаемое описание диагностики."
            "DiagnosticDto", "start", "Начальная позиция в тексте запроса или `null`, если позиция неприменима."
            "DiagnosticDto", "end", "Конечная позиция в тексте запроса или `null`, если позиция неприменима."
            "QueryResponseDto", "ok", "Признак успешного выполнения запроса без диагностик уровня error."
            "QueryResponseDto", "correlationId", "Идентификатор корреляции запроса."
            "QueryResponseDto", "columns", "Имена колонок результирующей таблицы."
            "QueryResponseDto", "rows", "Строки результирующей таблицы."
            "QueryResponseDto", "diagnostics", "Список диагностических сообщений."
        ]

    // Path, response code or `requestBody`, example name, summary, JSON value.
    let private examples =
        [
            "/api/v1/query",
            "200",
            "success",
            Some "Успешное выполнение запроса",
            """{"ok":true,"correlationId":"req-01941234-abcd-7000-8000-000000000001","columns":["id","name"],"rows":[["s-1","Иванов"],["s-4","Кузнецова"]],"diagnostics":[],"timingsMs":{"totalMs":3.42,"lexParseMs":0.85,"semanticPlanMs":0.41,"executionMs":2.16}}"""
            "/api/v1/query",
            "400",
            "invalidJson",
            Some "Некорректный JSON в теле запроса",
            """{"correlationId":"req-01941234-abcd-7000-8000-000000000002","error":"invalid_request","message":"Request body must be valid JSON matching QueryRequestDto."}"""
            "/api/v1/query",
            "413",
            "payloadTooLarge",
            Some "Превышен максимальный размер тела запроса",
            """{"correlationId":"req-01941234-abcd-7000-8000-000000000003","error":"payload_too_large","message":"Request body exceeds MaxRequestBodyBytes limit (65536 bytes)."}"""
            "/api/v1/query",
            "422",
            "unknownVariable",
            Some "Семантическая ошибка MQ300 с позицией",
            """{"ok":false,"correlationId":"req-01941234-abcd-7000-8000-000000000004","columns":[],"rows":[],"diagnostics":[{"code":"MQ300","severity":"error","message":"Variable '$c' is not declared.","start":{"line":2,"column":7},"end":{"line":2,"column":9}}],"timingsMs":{"totalMs":1.15,"lexParseMs":0.72,"semanticPlanMs":0.43,"executionMs":0.0}}"""
            "/api/v1/query",
            "503",
            "storageUnavailable",
            Some "Хранилище недоступно (MQ500)",
            """{"ok":false,"correlationId":"req-01941234-abcd-7000-8000-000000000005","columns":[],"rows":[],"diagnostics":[{"code":"MQ500","severity":"error","message":"Graph repository is unavailable.","start":null,"end":null}],"timingsMs":{"totalMs":5002.1,"lexParseMs":0.9,"semanticPlanMs":0.35,"executionMs":5000.85}}"""
            "/api/v1/query",
            "500",
            "internalError",
            Some "Внутренняя ошибка с correlationId",
            """{"correlationId":"req-01941234-abcd-7000-8000-000000000006"}"""
            "/api/v1/query",
            "requestBody",
            "studentsByCourse",
            Some "Выборка студентов второго курса",
            """{"query":"for $s in elements(\"Student\")\nwhere $s.Course = 2\nreturn { id: $s.Id, name: $s.Name }","parameters":{}}"""
            "/api/v1/examples",
            "200",
            "defaultExamples",
            Some "Пример списка запросов",
            """[{"id":"students-course","title":"Студенты второго курса","query":"for $s in elements(\"Student\")\nwhere $s.Course = 2\nreturn { id: $s.Id, name: $s.Name }","parameters":{}}]"""
            "/health/live", "200", "live", None, """{"status":"live"}"""
            "/health/ready", "200", "ready", None, """{"status":"ready","repository":"ok"}"""
            "/health/ready", "503", "unavailable", None, """{"status":"unavailable","repository":"unavailable"}"""
        ]
    // ---- application to the generated document ----
    let private requestIdHeader = "X-Request-Id"
    let private retryAfterHeader = "Retry-After"
    let private requestParameter = "XRequestIdHeader"
    let private jsonMediaType = "application/json"

    let private tagDescription = tagDescriptions |> Map.ofList

    let private operationTextById =
        operationText
        |> List.map (fun (operationId, summary, description) -> operationId, (summary, description))
        |> Map.ofList

    let private responseTextByStatus =
        responseText
        |> List.map (fun (operationId, status, text) -> (operationId, status), text)
        |> Map.ofList

    let private headerDescription = headerDescriptions |> Map.ofList
    let private schemaDescription = schemaDescriptions |> Map.ofList

    let private propertyDescription =
        propertyDescriptions
        |> List.map (fun (schema, name, text) -> (schema, name), text)
        |> Map.ofList

    let private schemaReference name (document: OpenApiDocument) =
        OpenApiSchemaReference(name, document) :> IOpenApiSchema

    let private headerReference name (document: OpenApiDocument) =
        OpenApiHeaderReference(name, document) :> IOpenApiHeader

    let private nullSchema =
        OpenApiSchema(Type = Nullable(JsonSchemaType.Null)) :> IOpenApiSchema

    let private textNode (value: string) =
        match JsonValue.Create(value) with
        | null -> raise (InvalidOperationException "A JSON string cannot be null.")
        | node -> node :> JsonNode

    let private parse (json: string) =
        match JsonNode.Parse(json) with
        | null -> raise (InvalidOperationException "A JSON document cannot be null.")
        | node -> node

    // OpenAPI.NET declares the members of a document optional, so the traversal below
    // supplies what is missing instead of trusting the generator's defaults.

    let private unexpected (what: string) =
        raise (InvalidOperationException $"The generated OpenAPI document has no {what}.")

    let private componentsOf (document: OpenApiDocument) =
        match document.Components with
        | null ->
            let created = OpenApiComponents()
            document.Components <- created
            created
        | existing -> existing

    let private schemasOf (components: OpenApiComponents) =
        match components.Schemas with
        | null ->
            let created = Dictionary<string, IOpenApiSchema>()
            components.Schemas <- created
            created :> IDictionary<string, IOpenApiSchema>
        | existing -> existing

    let private propertiesOf (schema: OpenApiSchema) =
        match schema.Properties with
        | null ->
            let created = Dictionary<string, IOpenApiSchema>()
            schema.Properties <- created
            created :> IDictionary<string, IOpenApiSchema>
        | existing -> existing

    let private property (schema: OpenApiSchema) name =
        match propertiesOf(schema)[name] with
        | :? OpenApiSchema as inlineProperty -> inlineProperty
        | _ -> raise (InvalidOperationException $"Schema property '{name}' is not an inline schema.")

    let private closeObject (schema: OpenApiSchema) =
        schema.AdditionalPropertiesAllowed <- false

    let private addComponents (document: OpenApiDocument) =
        let components = componentsOf document

        let parameter =
            OpenApiParameter(Name = requestIdHeader, In = Nullable(ParameterLocation.Header))

        parameter.Description <- requestParameterDescription

        parameter.Schema <-
            OpenApiSchema(Type = Nullable(JsonSchemaType.String), MaxLength = Nullable CorrelationId.maxLength)

        let parameters = Dictionary<string, IOpenApiParameter>()
        parameters[requestParameter] <- parameter
        components.Parameters <- parameters

        let requestId = OpenApiHeader(Description = headerDescription[requestIdHeader])
        requestId.Schema <- OpenApiSchema(Type = Nullable(JsonSchemaType.String))

        let retryAfter =
            OpenApiHeader(Description = headerDescription[retryAfterHeader], Required = true)

        retryAfter.Schema <- OpenApiSchema(Type = Nullable(JsonSchemaType.Integer), Minimum = "1")

        let headers = Dictionary<string, IOpenApiHeader>()
        headers[requestIdHeader] <- requestId
        headers[retryAfterHeader] <- retryAfter
        components.Headers <- headers

    let private addCellSchemas (document: OpenApiDocument) =
        let scalar =
            OpenApiSchema(
                Description = schemaDescription["ScalarValue"],
                Type =
                    Nullable(
                        JsonSchemaType.String
                        ||| JsonSchemaType.Number
                        ||| JsonSchemaType.Boolean
                        ||| JsonSchemaType.Null
                    )
            )

        let nested = OpenApiSchema(Type = Nullable(JsonSchemaType.Object))
        nested.AdditionalProperties <- schemaReference "QueryCellValue" document

        let cell = OpenApiSchema(Description = schemaDescription["QueryCellValue"])
        cell.OneOf <- [| schemaReference "ScalarValue" document; nested :> IOpenApiSchema |]

        let schemas = schemasOf (componentsOf document)
        schemas["ScalarValue"] <- scalar
        schemas["QueryCellValue"] <- cell

    /// Copies the descriptions of the contract onto a schema and its inline properties.
    let private describe (name: string) (schema: OpenApiSchema) =
        match schemaDescription.TryFind name with
        | Some description -> schema.Description <- description
        | None -> ()

        for KeyValue(propertyName, propertySchema) in propertiesOf schema do
            match propertySchema with
            | :? OpenApiSchema as inlineProperty ->
                match propertyDescription.TryFind(name, propertyName) with
                | Some description -> inlineProperty.Description <- description
                | None -> ()
            | _ -> ()

    let private completeSchema (document: OpenApiDocument) (name: string) (schema: OpenApiSchema) =
        let integer (target: OpenApiSchema) =
            target.Type <- Nullable(JsonSchemaType.Integer)
            target.Pattern <- null
            target.Minimum <- "1"

        let number (target: OpenApiSchema) =
            target.Type <- Nullable(JsonSchemaType.Number)
            target.Pattern <- null
            target.Minimum <- "0"

        let enumOf (values: string list) =
            values |> List.map textNode |> List.toArray

        match name with
        | "ScalarValue"
        | "QueryCellValue" -> ()
        | "QueryRequestDto" ->
            closeObject schema
            schema.Required <- HashSet<string>([ "query" ])

            let query = property schema "query"
            query.MinLength <- Nullable 1
            query.MaxLength <- Nullable 20000

            let parameters = property schema "parameters"
            parameters.Type <- Nullable(JsonSchemaType.Object)
            parameters.MaxProperties <- Nullable 32
            parameters.AdditionalProperties <- schemaReference "ScalarValue" document
        | "PositionDto" ->
            closeObject schema
            integer (property schema "line")
            integer (property schema "column")
        | "DiagnosticDto" ->
            closeObject schema
            (property schema "code").Pattern <- "^MQ[1-9][0-9]{2}$"
            (property schema "severity").Enum <- enumOf [ "error"; "warning" ]

            // A diagnostic without a span carries `null` positions.
            let positionOrNothing () =
                let position = OpenApiSchema()
                position.OneOf <- [| schemaReference "PositionDto" document; nullSchema |]
                position :> IOpenApiSchema

            (propertiesOf schema)["start"] <- positionOrNothing ()
            (propertiesOf schema)["end"] <- positionOrNothing ()
        | "TimingsDto" ->
            closeObject schema

            for timing in [ "totalMs"; "lexParseMs"; "semanticPlanMs"; "executionMs" ] do
                number (property schema timing)
        | "QueryResponseDto" ->
            closeObject schema

            // rows is an array of arrays of cells.
            match (property schema "rows").Items with
            | :? OpenApiSchema as cells -> cells.Items <- schemaReference "QueryCellValue" document
            | _ -> raise (InvalidOperationException "The generated rows property has no array schema.")

        | "ExampleDto" ->
            closeObject schema
            (property schema "parameters").AdditionalProperties <- schemaReference "ScalarValue" document
        | "HealthStatusDto" ->
            closeObject schema
            schema.Required <- HashSet<string>([ "status" ])
            (property schema "status").Enum <- enumOf [ "live"; "ready"; "unavailable" ]

            let repository = property schema "repository"
            repository.Type <- Nullable(JsonSchemaType.String)
            repository.Enum <- enumOf [ "ok"; "unavailable" ]
        | "ProblemErrorDto"
        | "InternalErrorDto" -> closeObject schema
        | _ -> ()

        describe name schema

    let private addExamples (content: IDictionary<string, OpenApiMediaType> | null) (path: string) (status: string) =
        let applicable =
            examples
            |> List.filter (fun (examplePath, exampleStatus, _, _, _) -> examplePath = path && exampleStatus = status)

        if not (List.isEmpty applicable) then
            let collection = Dictionary<string, IOpenApiExample>()

            for _, _, name, summary, value in applicable do
                let example = OpenApiExample()
                example.Value <- parse value

                match summary with
                | Some text -> example.Summary <- text
                | None -> ()

                collection[name] <- example

            match content with
            | null -> unexpected $"request or response body for '{path}' ({status})"
            | present ->
                match present.TryGetValue(jsonMediaType) with
                | true, mediaType -> mediaType.Examples <- collection
                | _ -> unexpected $"JSON media type for '{path}' ({status})"

    let private decorateOperation (document: OpenApiDocument) (path: string) (operation: OpenApiOperation) =
        match operation.OperationId with
        | null -> unexpected $"operation under '{path}' without an operationId"
        | operationId ->
            let summary, description = operationTextById[operationId]
            operation.Summary <- summary
            operation.Description <- description

            let carriesRequestId = path = "/api/v1/query" || path = "/api/v1/examples"

            if carriesRequestId then
                operation.Parameters <- [| OpenApiParameterReference(requestParameter, document) :> IOpenApiParameter |]

            match operation.RequestBody with
            | :? OpenApiRequestBody as body -> addExamples body.Content path "requestBody"
            | _ -> ()

            match operation.Responses with
            | null -> unexpected $"responses of '{path}'"
            | responses ->
                for KeyValue(status, response) in responses do
                    match response with
                    | :? OpenApiResponse as inlineResponse ->
                        inlineResponse.Description <- responseTextByStatus[operationId, status]

                        let headers = Dictionary<string, IOpenApiHeader>()

                        if status = "503" then
                            headers[retryAfterHeader] <- headerReference retryAfterHeader document

                        if carriesRequestId then
                            headers[requestIdHeader] <- headerReference requestIdHeader document

                        if headers.Count > 0 then
                            inlineResponse.Headers <- headers

                        addExamples inlineResponse.Content path status
                    | _ -> ()

    /// The generator excludes the document endpoint from its own document.
    let private addOpenApiPath (document: OpenApiDocument) =
        let schema = OpenApiSchema(Type = Nullable(JsonSchemaType.Object))
        schema.AdditionalPropertiesAllowed <- true

        let content = Dictionary<string, OpenApiMediaType>()
        content[jsonMediaType] <- OpenApiMediaType(Schema = schema)

        let responses = OpenApiResponses()
        responses["200"] <- OpenApiResponse(Content = content)

        let operation = OpenApiOperation(OperationId = "getOpenApiSpec")
        operation.Tags <- HashSet<OpenApiTagReference>([ OpenApiTagReference("System", document) ])
        operation.Responses <- responses

        let pathItem = OpenApiPathItem()
        pathItem.AddOperation(HttpMethod.Get, operation)
        document.Paths["/openapi/v1.json"] <- pathItem

    let apply (document: OpenApiDocument) =
        document.Info.Title <- "MetaQuery API"
        document.Info.Version <- "0.1.0"
        document.Info.Description <- infoDescription

        document.Servers <-
            ResizeArray<OpenApiServer>([ OpenApiServer(Url = "/", Description = "Текущий сервер MetaQuery API") ])

        match document.Tags with
        | null -> ()
        | tags ->
            for tag in tags do
                match tag.Name with
                | null -> ()
                | name ->
                    match tagDescription.TryFind name with
                    | Some description -> tag.Description <- description
                    | None -> ()

        addComponents document
        addCellSchemas document

        for KeyValue(name, schema) in (schemasOf << componentsOf) document do
            match schema with
            | :? OpenApiSchema as inlineSchema -> completeSchema document name inlineSchema
            | _ -> ()

        addOpenApiPath document

        for KeyValue(path, pathItem) in document.Paths do
            for KeyValue(_, operation) in pathItem.Operations do
                decorateOperation document path operation

    /// Registers the transformer that publishes the contract.
    let configure (options: OpenApiOptions) =
        options.AddDocumentTransformer(fun document _ _ ->
            apply document
            Task.CompletedTask)
        |> ignore
