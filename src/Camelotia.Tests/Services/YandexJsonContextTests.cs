// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Camelotia.Services.Apis.Yandex;
using Camelotia.Tests.Infrastructure;
using CsCheck;

namespace Camelotia.Tests.Services;

/// <summary>Property tests for the Yandex JSON metadata and its records.</summary>
public sealed class YandexJsonContextTests
{
    /// <summary>The most items one generated list holds.</summary>
    private const int MaxItems = 4;

    /// <summary>The longest generated random byte array.</summary>
    private const int MaxBytes = 64;

    /// <summary>JSON values of every kind, most of them the wrong kind for the field they land in.</summary>
    private static readonly string[] Values = ["null", "true", "0", "-1", "1.5", "1e999", "\"\"", "\"text\"", "\"2020-01-01T00:00:00+00:00\"", "\"not a date\"", "[]", "{}", "{\"a\":1}"];

    /// <summary>Generates a resource without children.</summary>
    private static readonly Gen<YandexResource> Leaves = Gen.Select(OAuthRedirectGenerators.Values, OAuthRedirectGenerators.Values, OAuthRedirectGenerators.Values, Gen.Long, Gen.DateTimeOffset)
        .Select(static (path, type, name, size, modified) => new YandexResource(path, type, name, size, modified, null));

    /// <summary>Generates a resource that may hold a list of leaves.</summary>
    private static readonly Gen<YandexResource> Trees = Gen.Select(Leaves, Leaves.List[0, MaxItems].Null(), Gen.Int)
        .Select(static (leaf, children, total) => leaf with { Embedded = children is null ? null : new(children, total) });

    /// <summary>Generates JSON values of every kind.</summary>
    private static readonly Gen<string> JsonValues = Gen.OneOf(Values);

    /// <summary>Generates objects shaped like Yandex replies but with values of the wrong kind.</summary>
    private static readonly Gen<string> HostileJson = Gen.Select(JsonValues, JsonValues, JsonValues, JsonValues)
        .Select(static (a, b, c, d) => $$$"""
            {"path":{{{a}}},"type":{{{b}}},"name":{{{c}}},"size":{{{d}}},"modified":{{{a}}},"href":{{{b}}},"access_token":{{{c}}},
            "_embedded":{"total":{{{d}}},"items":[{"path":{{{a}}},"type":{{{b}}},"name":{{{c}}},"size":{{{d}}},"modified":{{{b}}}}]}}
            """);

    /// <summary>Round-trips a resource tree, with its embedded list and offsets, through the metadata.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task Resource_RoundTripsThroughTheJsonContext() =>
        await Assert.That(static () => Trees.SampleAsync(async static tree =>
        {
            var json = JsonSerializer.Serialize(tree, YandexJsonContext.Default.YandexResource);
            var read = JsonSerializer.Deserialize(json, YandexJsonContext.Default.YandexResource)!;

            await Assert.That(JsonSerializer.Serialize(read, YandexJsonContext.Default.YandexResource)).IsEqualTo(json);
            await Assert.That(read.Path).IsEqualTo(tree.Path);
            await Assert.That(read.Modified).IsEqualTo(tree.Modified);
            await Assert.That(read.Modified.Offset).IsEqualTo(tree.Modified.Offset);
            await Assert.That(read.Embedded?.Total).IsEqualTo(tree.Embedded?.Total);
            await Assert.That(read.Embedded?.Items.Count).IsEqualTo(tree.Embedded?.Items.Count);
        })).ThrowsNothing();

    /// <summary>Round-trips a link and a token.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task LinkAndToken_RoundTripThroughTheJsonContext() =>
        await Assert.That(static () => OAuthRedirectGenerators.Values.SampleAsync(async static text =>
        {
            YandexLink link = new(text);
            YandexToken token = new(text);

            await Assert.That(JsonSerializer.Deserialize(JsonSerializer.Serialize(link, YandexJsonContext.Default.YandexLink), YandexJsonContext.Default.YandexLink)).IsEqualTo(link);
            await Assert.That(JsonSerializer.Serialize(token, YandexJsonContext.Default.YandexToken)).Contains($"\"access_token\":\"{JsonEncodedText.Encode(text)}\"");
        })).ThrowsNothing();

    /// <summary>Reads random bytes with every Yandex type and either succeeds or throws a <see cref="JsonException"/>.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task Deserialize_RandomBytesThrowOnlyJsonExceptions() =>
        await Assert.That(static () => Gen.Byte.Array[0, MaxBytes].Sample(ReadAll)).ThrowsNothing();

    /// <summary>Reads Yandex shaped JSON whose values have the wrong kind and either succeeds or throws a <see cref="JsonException"/>.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task Deserialize_WrongKindsThrowOnlyJsonExceptions() =>
        await Assert.That(static () => HostileJson.Select(Encoding.UTF8.GetBytes).Sample(ReadAll)).ThrowsNothing();

    /// <summary>Reads the bytes as every Yandex type. Only a <see cref="JsonException"/> may escape a read.</summary>
    /// <param name="bytes">The bytes.</param>
    private static void ReadAll(byte[] bytes)
    {
        Read(bytes, YandexJsonContext.Default.YandexResource);
        Read(bytes, YandexJsonContext.Default.YandexLink);
        Read(bytes, YandexJsonContext.Default.YandexToken);
    }

    /// <summary>Reads the bytes as one type.</summary>
    /// <typeparam name="T">The type to read.</typeparam>
    /// <param name="bytes">The bytes.</param>
    /// <param name="info">The metadata for the type.</param>
    private static void Read<T>(byte[] bytes, JsonTypeInfo<T> info)
    {
        try
        {
            _ = JsonSerializer.Deserialize(bytes, info);
        }
        catch (JsonException)
        {
            // Rejecting malformed input this way is the allowed outcome.
        }
    }
}
