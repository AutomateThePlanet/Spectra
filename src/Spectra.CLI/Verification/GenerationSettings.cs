using Spectra.Core.Config;
using Spectra.Core.Models.Config;

namespace Spectra.CLI.Verification;

/// <summary>
/// The generation settings the verification commands act on: <c>generation.critic_parallelism</c> and
/// <c>generation.repair</c>. Read leniently — a missing or unreadable config gives the defaults; an invalid value is
/// reported by the commands that load the config with the checked loader (<c>CONFIG_INVALID</c>).
/// </summary>
public sealed record GenerationSettings(int CriticParallelism, string Repair)
{
    public static GenerationSettings Defaults { get; } =
        new(GenerationConfig.DefaultCriticParallelism, GenerationConfig.RepairAuto);

    public static async Task<GenerationSettings> LoadAsync(string root, CancellationToken ct = default)
    {
        try
        {
            var loaded = await ConfigLoader.LoadForReadAsync(root, ConfigSections.None, ct);
            if (!loaded.IsSuccess || loaded.Config?.Generation is not { } generation)
            {
                return Defaults;
            }

            return new GenerationSettings(generation.EffectiveCriticParallelism, generation.EffectiveRepair);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Defaults;
        }
    }
}
