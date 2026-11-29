using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace EDDiscoverySystemsDB;

public record class SystemsDBSettings
{

    [Required]
    public required string BasePath { get; init; }

    public string? SystemsFileName { get; init; }

    public string? SystemsURL { get; init; }

    public string? NamesFileName { get; init; }

    public int EstimatedSystemCount { get; init; }

    public DateTimeOffset? EstimatedSystemCountEpoch { get; init; }

    public int? EstimatedSystemsPerDay { get; init; }

    public double? EstimatedSystemRowCompressedSize { get; init; }

    public string? CompressionMethod { get; init; }

    [ValidateEnumeratedItems]
    public List<CopySettings> CopyTo { get; init; } = [];
};
