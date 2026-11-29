using System.ComponentModel.DataAnnotations;

namespace EDDiscoverySystemsDB;

public class CopySettings
{
    public bool UseSCP { get; init; }

    public bool UseRsync { get; init; }

    [Required]
    public required string Destination { get; init; }

    public string[]? CopyExtraArguments { get; init; }
}
