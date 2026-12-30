using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Exceptions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.Serialization;
using optimizerDuck.Resources.Languages;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.System.Primitives;

namespace optimizerDuck.Domain.Revert.Steps;

/// <summary>
///     Represents a revert step that restores a Windows service to its original startup type.
/// </summary>
public class ServiceRevertStep : IRevertStep
{
    /// <summary>
    ///     Gets or sets the name of the Windows service to restore.
    /// </summary>
    public string ServiceName { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the original startup type to restore the service to.
    /// </summary>
    public ServiceStartupType OriginalStartupType { get; set; }

    /// <inheritdoc />
    public string Type => "Service";

    /// <inheritdoc />
    public string Description =>
        Loc.Instance["Revert.Service.Description.Restore", ServiceName, OriginalStartupType];

    /// <inheritdoc />
    public async Task<bool> ExecuteAsync(RevertContext context, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(ServiceName) || !Enum.IsDefined(OriginalStartupType))
            throw new StepExecutionException(
                Loc.Instance["Revert.Error.StepFailed"],
                "Invalid service name or startup type in the backup."
            );

        var opCall = new OpCall { Logger = logger, Changes = context.Changes };
        var result = await ServiceProcessService
            .ChangeServiceStartupTypeAsync(
                opCall,
                new ServiceItem { Name = ServiceName, StartupType = OriginalStartupType }
            )
            .ConfigureAwait(false);

        if (!result.Ok)
        {
            // Fail closed: access-denied returns false so RevertManager records a failed
            // step; every other failure throws with provider error detail.
            var accessDenied = ServiceStrings.Format(
                ServiceStrings.ServiceInfoAccessDenied,
                ServiceName
            );
            if (string.Equals(result.Error, accessDenied, StringComparison.Ordinal))
                return false;
            throw new StepExecutionException(result.Error ?? Description, result.ErrorDetail);
        }

        var (actual, notFound) = await ServiceProcessService
            .GetStartupTypeAsync(ServiceName, opCall.Logger)
            .ConfigureAwait(false);

        // a missing service has nothing to restore.
        if (notFound)
            return true;

        // null without NotFound means the query failed; never report an unverified restore.
        if (actual is null)
            throw new StepExecutionException(
                $"Service verify failed for {ServiceName}: could not query the current startup type.",
                null
            );

        if (actual.Value != OriginalStartupType)
            throw new StepExecutionException(
                $"Service verify failed for {ServiceName}: expected {OriginalStartupType}, actual={actual.Value}",
                null
            );
        return true;
    }

    /// <inheritdoc />
    public JsonObject ToData()
    {
        return new JsonObject
        {
            [nameof(ServiceName)] = ServiceName,
            [nameof(OriginalStartupType)] = OriginalStartupType.ToString(),
        };
    }

    /// <summary>
    ///     Deserializes a <see cref="ServiceRevertStep" /> from JSON data.
    /// </summary>
    /// <param name="data">The JSON data to deserialize.</param>
    /// <returns>A new <see cref="ServiceRevertStep" /> instance.</returns>
    public static ServiceRevertStep FromData(JsonObject data)
    {
        var startup = JsonNodeHelpers.AsString(data[nameof(OriginalStartupType)]);
        if (
            startup is null
            || startup.Contains(',')
            || !Enum.TryParse<ServiceStartupType>(startup, out var type)
            || !Enum.IsDefined(type)
        )
            throw new FormatException("The service backup requires a valid startup type.");

        return new ServiceRevertStep
        {
            ServiceName = data[nameof(ServiceName)]?.GetValue<string>()
                ?? throw new FormatException("The service backup is missing its name."),
            OriginalStartupType = type,
        };
    }
}
