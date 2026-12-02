using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.Options;

namespace CampusResourceBooking.Api.Validation;

internal static class JsonValidationErrors
{
    public static IActionResult UseFieldNames(ActionContext context, IActionResult response)
    {
        if (response is not ObjectResult { Value: ValidationProblemDetails problem } ||
            !problem.Errors.Keys.Any(IsBodyBindingError))
        {
            return response;
        }

        var bodyParameter = context.ActionDescriptor.Parameters
            .FirstOrDefault(parameter => parameter.BindingInfo?.BindingSource == BindingSource.Body);
        if (bodyParameter is null)
        {
            return response;
        }

        var jsonOptions = context.HttpContext.RequestServices.GetRequiredService<IOptions<JsonOptions>>().Value;
        var declaredFieldNames = jsonOptions.JsonSerializerOptions.GetTypeInfo(bodyParameter.ParameterType).Properties
            .Select(property => property.Name)
            .ToArray();

        // A body binding error can also produce a required error under the action parameter's name.
        problem.Errors = problem.Errors
            .Where(error => error.Key != bodyParameter.Name)
            .GroupBy(error => ToFieldName(error.Key, declaredFieldNames), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.SelectMany(error => error.Value).ToArray(),
                StringComparer.Ordinal);
        return response;
    }

    private static bool IsBodyBindingError(string key) => key is "" or "$" ||
        key.StartsWith("$.", StringComparison.Ordinal) || key.StartsWith("$[", StringComparison.Ordinal);

    private static string ToFieldName(string key, string[] declaredFieldNames) => key switch
    {
        "$" => "",
        _ when key.StartsWith("$.", StringComparison.Ordinal) =>
            declaredFieldNames.FirstOrDefault(name => name.Equals(key[2..], StringComparison.OrdinalIgnoreCase)) ??
            string.Join('.', key[2..].Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName)),
        _ when key.StartsWith("$[", StringComparison.Ordinal) => key[1..],
        _ => key
    };
}
