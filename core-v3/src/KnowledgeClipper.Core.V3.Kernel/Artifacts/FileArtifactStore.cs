using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KnowledgeClipper.Core.V3.Contracts;
using KnowledgeClipper.Core.V3.Kernel.Common;

namespace KnowledgeClipper.Core.V3.Kernel.Artifacts;

internal sealed record VerifiedRepresentation(
    ArtifactRepresentation Descriptor,
    string FullPath,
    byte[] Content);

internal sealed record VerifiedArtifactSet(
    ArtifactEnvelope Envelope,
    string ManifestSha256,
    IReadOnlyDictionary<string, VerifiedRepresentation> Representations)
{
    public VerifiedRepresentation Primary => Representations[Envelope.PrimaryRepresentation];
}

internal sealed class FileArtifactStore
{
    private const string ManifestName = "artifact.json";
    private readonly string _root;

    public FileArtifactStore(string root, string storeId)
    {
        _root = Path.GetFullPath(root);
        StoreId = RequireIdentifier(storeId, nameof(storeId));
    }

    public string StoreId { get; }

    public async Task<ArtifactReference> PublishAsync(
        ArtifactEnvelope envelope,
        IReadOnlyDictionary<string, ReadOnlyMemory<byte>> contentByRepresentationId,
        CancellationToken cancellationToken)
    {
        ValidateEnvelope(envelope, StoreId);
        if (!string.Equals(envelope.StoreId, StoreId, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Artifact store id does not match the target store.");
        }

        var target = ResolveStoreArtifactDirectory(envelope.ArtifactId);
        if (Directory.Exists(target) || File.Exists(target))
        {
            throw new IOException($"Artifact '{envelope.ArtifactId}' already exists.");
        }

        Directory.CreateDirectory(_root);
        var pending = Path.Combine(_root, $".pending-{Guid.NewGuid():N}");
        Directory.CreateDirectory(pending);
        var committed = false;
        try
        {
            foreach (var representation in envelope.Representations)
            {
                if (!contentByRepresentationId.TryGetValue(representation.Id, out var content))
                {
                    throw new InvalidDataException($"Missing content for representation '{representation.Id}'.");
                }

                VerifyDeclaredContent(representation, content.Span);
                var destination = ResolveRelativePath(pending, representation.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                await File.WriteAllBytesAsync(destination, content.ToArray(), cancellationToken).ConfigureAwait(false);
            }

            if (contentByRepresentationId.Count != envelope.Representations.Count)
            {
                throw new InvalidDataException("Undeclared representation content was supplied.");
            }

            var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(envelope, KernelJson.Options);
            await File.WriteAllBytesAsync(Path.Combine(pending, ManifestName), manifestBytes, cancellationToken).ConfigureAwait(false);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Directory.Move(pending, target);
            committed = true;

            return new ArtifactReference(
                KernelSchemas.ArtifactReference,
                envelope.ArtifactId,
                envelope.Kind,
                envelope.Contract,
                new ArtifactDigest("sha256", Convert.ToHexString(SHA256.HashData(manifestBytes))),
                StoreId);
        }
        finally
        {
            if (!committed && Directory.Exists(pending))
            {
                Directory.Delete(pending, recursive: true);
            }
        }
    }

    public async Task<VerifiedArtifactSet> OpenVerifiedAsync(
        ArtifactReference reference,
        string? expectedKind,
        string? expectedContract,
        CancellationToken cancellationToken)
    {
        if (reference.Schema != KernelSchemas.ArtifactReference)
        {
            throw new InvalidDataException($"Unsupported artifact reference schema '{reference.Schema}'.");
        }

        if (!string.Equals(reference.StoreId, StoreId, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Artifact reference targets a different store.");
        }

        var manifestPath = Path.Combine(ResolveStoreArtifactDirectory(reference.ArtifactId), ManifestName);
        var manifestBytes = await File.ReadAllBytesAsync(manifestPath, cancellationToken).ConfigureAwait(false);
        VerifyDigest(reference.ManifestDigest, manifestBytes, "artifact manifest");
        using var document = StrictJson.Parse(manifestBytes, manifestPath);
        var envelope = document.RootElement.Deserialize<ArtifactEnvelope>(KernelJson.Options)
            ?? throw new InvalidDataException("Artifact envelope deserialized to null.");
        ValidateEnvelope(envelope, StoreId);
        Require(string.Equals(envelope.ArtifactId, reference.ArtifactId, StringComparison.Ordinal), "Artifact id differs from its reference.");
        Require(string.Equals(envelope.Kind, reference.Kind, StringComparison.Ordinal), "Artifact kind differs from its reference.");
        Require(string.Equals(envelope.Contract, reference.Contract, StringComparison.Ordinal), "Artifact contract differs from its reference.");
        if (expectedKind is not null)
        {
            Require(string.Equals(envelope.Kind, expectedKind, StringComparison.Ordinal), "Artifact kind is not the expected kind.");
        }

        if (expectedContract is not null)
        {
            Require(string.Equals(envelope.Contract, expectedContract, StringComparison.Ordinal), "Artifact contract is not the expected contract.");
        }

        var artifactDirectory = Path.GetDirectoryName(manifestPath)!;
        var verified = await VerifyRepresentationsAsync(envelope.Representations, artifactDirectory, cancellationToken).ConfigureAwait(false);
        return new VerifiedArtifactSet(envelope, Convert.ToHexString(SHA256.HashData(manifestBytes)), verified);
    }

    public static async Task<VerifiedArtifactSet> OpenLegacyV1AndUpconvertAsync(
        string manifestPath,
        string legacyArtifactRoot,
        CancellationToken cancellationToken)
    {
        var root = Path.GetFullPath(legacyArtifactRoot);
        var fullManifestPath = Path.GetFullPath(manifestPath);
        EnsureWithinRoot(root, fullManifestPath, "legacy manifest");
        var manifestBytes = await File.ReadAllBytesAsync(fullManifestPath, cancellationToken).ConfigureAwait(false);
        using var document = StrictJson.Parse(manifestBytes, fullManifestPath);
        var json = document.RootElement;
        Require(json.ValueKind == JsonValueKind.Object, "Legacy artifact manifest must be an object.");
        Require(GetRequiredString(json, "schemaVersion") == "1.0.0", "Legacy artifact schemaVersion must be 1.0.0.");

        var artifactId = RequireIdentifier(GetRequiredString(json, "artifactId"), "artifactId");
        var kind = RequireNonEmpty(GetRequiredString(json, "kind"), "kind");
        var contract = RequireNonEmpty(GetRequiredString(json, "contractVersion"), "contractVersion");
        var dataClass = json.TryGetProperty("dataClass", out var dataClassElement) && dataClassElement.ValueKind == JsonValueKind.String
            ? dataClassElement.GetString()!
            : "unspecified";

        if (!json.TryGetProperty("files", out var filesElement) || filesElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Legacy artifact files must be an array.");
        }

        var legacyFiles = new List<LegacyFile>();
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in filesElement.EnumerateArray())
        {
            var path = GetRequiredString(item, "path");
            ValidateRelativePath(path);
            Require(paths.Add(path), $"Duplicate legacy artifact file path '{path}'.");
            var bytes = GetRequiredInt64(item, "bytes");
            var sha256 = GetRequiredString(item, "sha256");
            Require(IsSha256(sha256), $"Legacy artifact file '{path}' has an invalid SHA-256.");
            var mediaType = GetRequiredString(item, "mediaType");
            legacyFiles.Add(new LegacyFile(path, mediaType, bytes, sha256));
        }

        Require(legacyFiles.Count > 0, "Legacy artifact must declare at least one file.");
        string primaryPath;
        if (json.TryGetProperty("metadata", out var metadata) && metadata.ValueKind == JsonValueKind.Object &&
            metadata.TryGetProperty("entrypoint", out var entrypoint) && entrypoint.ValueKind == JsonValueKind.String)
        {
            primaryPath = entrypoint.GetString()!;
            ValidateRelativePath(primaryPath);
            Require(legacyFiles.Count(file => string.Equals(file.Path, primaryPath, StringComparison.Ordinal)) == 1,
                "Legacy metadata.entrypoint must identify exactly one declared file.");
        }
        else
        {
            Require(legacyFiles.Count == 1, "A multi-file legacy artifact requires metadata.entrypoint.");
            primaryPath = legacyFiles[0].Path;
        }

        var representations = new List<ArtifactRepresentation>(legacyFiles.Count);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in legacyFiles)
        {
            var isPrimary = string.Equals(file.Path, primaryPath, StringComparison.Ordinal);
            var id = isPrimary ? "primary" : MakeRepresentationId(file.Path, ids);
            ids.Add(id);
            representations.Add(new ArtifactRepresentation(
                id,
                file.Path,
                file.MediaType,
                Schema: null,
                new ArtifactDigest("sha256", file.Sha256),
                file.Bytes,
                new[] { isPrimary ? "primary" : "supporting" }));
        }

        var producer = "legacy-v1";
        if (json.TryGetProperty("producer", out var producerElement) && producerElement.ValueKind == JsonValueKind.Object &&
            producerElement.TryGetProperty("workerId", out var workerId) && workerId.ValueKind == JsonValueKind.String)
        {
            producer = workerId.GetString()!;
        }

        var envelope = new ArtifactEnvelope(
            KernelSchemas.Artifact,
            artifactId,
            kind,
            contract,
            "legacy-v1-shadow",
            representations,
            "primary",
            new ArtifactProvenance(producer, Array.Empty<ArtifactReference>()),
            new ArtifactPolicies(dataClass, "legacy-policy"));
        ValidateEnvelope(envelope, envelope.StoreId);
        var verified = await VerifyRepresentationsAsync(envelope.Representations, root, cancellationToken).ConfigureAwait(false);
        return new VerifiedArtifactSet(envelope, Convert.ToHexString(SHA256.HashData(manifestBytes)), verified);
    }

    private string ResolveStoreArtifactDirectory(string artifactId)
    {
        RequireIdentifier(artifactId, nameof(artifactId));
        return ResolveRelativePath(_root, $"artifacts/{artifactId}");
    }

    private static async Task<IReadOnlyDictionary<string, VerifiedRepresentation>> VerifyRepresentationsAsync(
        IReadOnlyList<ArtifactRepresentation> representations,
        string contentRoot,
        CancellationToken cancellationToken)
    {
        var verified = new Dictionary<string, VerifiedRepresentation>(StringComparer.Ordinal);
        foreach (var representation in representations)
        {
            var path = ResolveRelativePath(contentRoot, representation.Path);
            var content = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            VerifyDeclaredContent(representation, content);
            verified.Add(representation.Id, new VerifiedRepresentation(representation, path, content));
        }

        return verified;
    }

    private static void VerifyDeclaredContent(ArtifactRepresentation representation, ReadOnlySpan<byte> content)
    {
        Require(content.Length == representation.Bytes, $"Byte count mismatch for representation '{representation.Id}'.");
        VerifyDigest(representation.Digest, content, $"representation '{representation.Id}'");
    }

    private static void VerifyDigest(ArtifactDigest digest, ReadOnlySpan<byte> content, string label)
    {
        Require(string.Equals(digest.Algorithm, "sha256", StringComparison.Ordinal), $"Unsupported digest algorithm for {label}.");
        Require(IsSha256(digest.Value), $"Invalid SHA-256 for {label}.");
        var actual = Convert.ToHexString(SHA256.HashData(content));
        Require(string.Equals(actual, digest.Value, StringComparison.OrdinalIgnoreCase), $"SHA-256 mismatch for {label}.");
    }

    private static void ValidateEnvelope(ArtifactEnvelope envelope, string expectedStoreId)
    {
        Require(envelope.Schema == KernelSchemas.Artifact, "Artifact envelope schema is not current.");
        RequireIdentifier(envelope.ArtifactId, nameof(envelope.ArtifactId));
        RequireNonEmpty(envelope.Kind, nameof(envelope.Kind));
        RequireNonEmpty(envelope.Contract, nameof(envelope.Contract));
        Require(envelope.StoreId == expectedStoreId, "Artifact envelope store id is invalid.");
        Require(envelope.Representations.Count > 0, "Artifact envelope requires at least one representation.");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var representation in envelope.Representations)
        {
            RequireIdentifier(representation.Id, "representation.id");
            Require(ids.Add(representation.Id), $"Duplicate representation id '{representation.Id}'.");
            ValidateRelativePath(representation.Path);
            Require(paths.Add(representation.Path), $"Duplicate representation path '{representation.Path}'.");
            Require(representation.Bytes >= 0, $"Representation '{representation.Id}' has a negative byte count.");
            Require(!string.IsNullOrWhiteSpace(representation.MediaType), $"Representation '{representation.Id}' requires a media type.");
            Require(representation.Roles.Count > 0, $"Representation '{representation.Id}' requires at least one role.");
            Require(string.Equals(representation.Digest.Algorithm, "sha256", StringComparison.Ordinal), $"Representation '{representation.Id}' must use SHA-256.");
            Require(IsSha256(representation.Digest.Value), $"Representation '{representation.Id}' has an invalid SHA-256.");
        }

        Require(ids.Contains(envelope.PrimaryRepresentation), "primaryRepresentation must identify exactly one representation.");
        Require(envelope.Representations.Count(item => item.Roles.Contains("primary", StringComparer.Ordinal)) == 1,
            "Artifact envelope must contain exactly one primary role.");
        Require(envelope.Representations.Single(item => item.Roles.Contains("primary", StringComparer.Ordinal)).Id == envelope.PrimaryRepresentation,
            "primaryRepresentation and the primary role differ.");
    }

    private static string ResolveRelativePath(string root, string relativePath)
    {
        ValidateRelativePath(relativePath);
        var fullRoot = Path.GetFullPath(root);
        var fullPath = Path.GetFullPath(Path.Combine(fullRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        EnsureWithinRoot(fullRoot, fullPath, relativePath);
        var canonical = Path.GetRelativePath(fullRoot, fullPath).Replace(Path.DirectorySeparatorChar, '/');
        Require(string.Equals(canonical, relativePath, StringComparison.Ordinal), $"Noncanonical artifact path '{relativePath}'.");
        return fullPath;
    }

    private static void ValidateRelativePath(string path)
    {
        Require(!string.IsNullOrWhiteSpace(path), "Artifact path is required.");
        Require(!Path.IsPathRooted(path), $"Artifact path must be relative: {path}");
        Require(!path.Contains('\\', StringComparison.Ordinal), $"Artifact path must use forward slashes: {path}");
        Require(!path.Contains(':', StringComparison.Ordinal), $"Artifact path cannot contain a drive or URI separator: {path}");
        Require(path.Split('/').All(segment => segment.Length > 0 && segment is not "." and not ".."), $"Artifact path is not canonical: {path}");
    }

    private static void EnsureWithinRoot(string root, string path, string label)
    {
        var fullRoot = Path.GetFullPath(root);
        var boundary = fullRoot.EndsWith(Path.DirectorySeparatorChar) ? fullRoot : fullRoot + Path.DirectorySeparatorChar;
        Require(path.StartsWith(boundary, StringComparison.OrdinalIgnoreCase), $"{label} escapes the artifact root.");
    }

    private static string MakeRepresentationId(string path, HashSet<string> existing)
    {
        var stem = Path.GetFileNameWithoutExtension(path);
        var builder = new StringBuilder();
        foreach (var ch in stem)
        {
            builder.Append(char.IsLetterOrDigit(ch) || ch is '.' or '_' or '-' ? char.ToLowerInvariant(ch) : '-');
        }

        var candidate = builder.Length == 0 ? "supporting" : builder.ToString();
        var suffix = 2;
        while (existing.Contains(candidate) || candidate == "primary")
        {
            candidate = $"{builder}-{suffix}";
            suffix++;
        }

        return candidate;
    }

    private static string GetRequiredString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property) || property.ValueKind != JsonValueKind.String)
        {
            throw new InvalidDataException($"Required string property '{propertyName}' is missing.");
        }

        return property.GetString()!;
    }

    private static long GetRequiredInt64(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property) || property.ValueKind != JsonValueKind.Number || !property.TryGetInt64(out var value))
        {
            throw new InvalidDataException($"Required integer property '{propertyName}' is missing.");
        }

        return value;
    }

    private static string RequireIdentifier(string value, string name)
    {
        Require(!string.IsNullOrWhiteSpace(value) && value.Length <= 128 && value.All(ch => char.IsLetterOrDigit(ch) || ch is '.' or '_' or '-'),
            $"{name} is not a valid identifier.");
        return value;
    }

    private static string RequireNonEmpty(string value, string name)
    {
        Require(!string.IsNullOrWhiteSpace(value), $"{name} is required.");
        return value;
    }

    private static bool IsSha256(string value)
    {
        return value.Length == 64 && value.All(Uri.IsHexDigit);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }

    private sealed record LegacyFile(string Path, string MediaType, long Bytes, string Sha256);
}
