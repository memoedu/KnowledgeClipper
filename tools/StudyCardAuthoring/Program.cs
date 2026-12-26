using System.Text;
using System.Text.Json;
using KnowledgeClipper.Workflow;

var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
Console.InputEncoding = Console.OutputEncoding = new UTF8Encoding(false);
if (args is ["revision"])
{
    Console.WriteLine(StudyCardAuthoring.Revision);
    return 0;
}

try
{
    using var request = JsonDocument.Parse(await Console.In.ReadToEndAsync());
    var body = request.RootElement;
    string Field(string name) => body.GetProperty(name).GetString() ?? throw new InvalidDataException("Empty required field.");
    var subject = body.TryGetProperty("subject", out var givenSubject) ? givenSubject.GetString() : null;
    var cardMode = body.TryGetProperty("cardMode", out var mode) ? mode.GetString() ?? "" : StudyCardAuthoring.ApplicationMode;
    var count = body.TryGetProperty("cardsPerPoint", out var cardsPerPoint) ? cardsPerPoint.GetInt32() : 1;
    StudyCandidate[] Selected() => body.GetProperty("candidates").Deserialize<StudyCandidate[]>(json)
        ?? throw new InvalidDataException("Missing selected candidates.");

    object result = args switch
    {
        ["plan"] => StudyCardAuthoring.Plan(Field("material"), subject, Field("language"),
            wholeBlock: body.TryGetProperty("wholeBlock", out var wholeBlock) && wholeBlock.GetBoolean()),
        ["read-plan"] => StudyCardAuthoring.ReadPlan(Field("output"), Field("material"), body.GetProperty("imageCount").GetInt32(), subject),
        ["questions"] => StudyCardAuthoring.Questions(Selected(), Field("language"), cardMode, count),
        ["read-questions"] => StudyCardAuthoring.ReadQuestions(Field("output"), Selected(), cardMode, count),
        ["repair"] => StudyCardAuthoring.Repair(new(Field("instructions"), Field("input")),
            body.TryGetProperty("failureHint", out var hint) && hint.ValueKind == JsonValueKind.String ? hint.GetString() : null),
        _ => throw new InvalidDataException("Unknown command."),
    };
    Console.WriteLine(JsonSerializer.Serialize(result, json));
    return 0;
}
catch (InvalidDataException error) when (args is ["read-plan"] or ["read-questions"])
{
    if (StudyCardAuthoring.ValidationHint(error.Message) is { } hint)
        Console.Error.WriteLine("study_validation:" + hint);
    else
        Console.Error.WriteLine("Invalid study-card authoring request or result.");
    return 1;
}
catch (Exception error) when (error is JsonException or InvalidDataException or KeyNotFoundException or InvalidOperationException or FormatException)
{
    Console.Error.WriteLine("Invalid study-card authoring request or result.");
    return 1;
}
