using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace CampusResourceBooking.Api.Validation;

internal static class JsonValidationErrors
{
    public static IActionResult UseFieldNames(ActionContext context, IActionResult response)
    {
        if (response is not ObjectResult { Value: ValidationProblemDetails problem } ||
            !problem.Errors.Keys.Any(IsJsonPath))
        {
            return response;
        }

        // A JSON conversion error can also produce a required error for the unbound body parameter.
        var bodyParameterNames = context.ActionDescriptor.Parameters
            .Where(parameter => parameter.BindingInfo?.BindingSource == BindingSource.Body)
            .Select(parameter => parameter.Name)
            .ToHashSet(StringComparer.Ordinal);

        problem.Errors = problem.Errors
            .Where(error => !bodyParameterNames.Contains(error.Key))
            .GroupBy(error => ToFieldName(error.Key), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.SelectMany(error => error.Value).ToArray(),
                StringComparer.Ordinal);
        return response;
    }

    private static bool IsJsonPath(string key) => key == "$" ||
        key.StartsWith("$.", StringComparison.Ordinal) || key.StartsWith("$[", StringComparison.Ordinal);

    private static string ToFieldName(string key) => key switch
    {
        "$" => "",
        _ when key.StartsWith("$.", StringComparison.Ordinal) =>
            string.Join('.', key[2..].Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName)),
        _ when key.StartsWith("$[", StringComparison.Ordinal) => key[1..],
        _ => key
    };
}
