// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Camelotia.Services.Apis.Vk;
using CsCheck;

namespace Camelotia.Tests.Services;

/// <summary>Property tests for <see cref="VkReply{T}"/> and the VK JSON metadata.</summary>
public sealed class VkReplyTests
{
    /// <summary>The longest list the tests generate.</summary>
    private const int MaxItems = 5;

    /// <summary>The longest generated random byte array.</summary>
    private const int MaxBytes = 64;

    /// <summary>The longest generated title, in pieces.</summary>
    private const int MaxPieces = 8;

    /// <summary>Text that needs JSON escaping, plus text outside ASCII.</summary>
    private static readonly string[] Pieces = ["a", "Z", "0", " ", "\"", "\\", "/", "\n", "\t", "\u0001", "\u2028", "é", "中", "😀", "{", "}", "[", "]", ","];

    /// <summary>JSON values of every kind, most of them the wrong kind for the field they land in.</summary>
    private static readonly string[] Values = ["null", "true", "false", "0", "1", "-1", "1.5", "1e999", "9223372036854775808", "\"\"", "\"text\"", "[]", "[1,2]", "{}", "{\"a\":1}"];

    /// <summary>Generates text that may need JSON escaping.</summary>
    private static readonly Gen<string> Texts = Gen.OneOf(Pieces).List[0, MaxPieces].Select(Append);

    /// <summary>Generates VK documents over the full range of every number.</summary>
    private static readonly Gen<VkDocument> Documents = Gen.Select(Gen.Long, Gen.Long, Texts, Gen.Long, Gen.Long, Texts)
        .Select(static (id, owner, title, size, date, url) => new VkDocument(id, owner, title, size, date, url));

    /// <summary>Generates VK failures.</summary>
    private static readonly Gen<VkError> Errors = Gen.Select(Gen.Int, Texts).Select(static (code, message) => new VkError(code, message));

    /// <summary>Generates JSON values of every kind.</summary>
    private static readonly Gen<string> JsonValues = Gen.OneOf(Values);

    /// <summary>Generates JSON objects shaped like VK replies but with values of the wrong kind.</summary>
    private static readonly Gen<string> HostileJson = Gen.Select(JsonValues, JsonValues, JsonValues, JsonValues, JsonValues, JsonValues)
        .Select(static (a, b, c, d, e, f) => $$"""
            {"response":{"count":{{a}},"items":[{"id":{{b}},"owner_id":{{c}},"title":{{d}},"size":{{e}},"date":{{f}},"url":{{a}}}],
            "upload_url":{{b}},"file":{{c}},"error":{{d}},"type":{{e}},"doc":{{f}}},
            "error":{"error_code":{{a}},"error_msg":{{b}}},
            "access_token":{{c}},"user_id":{{d}},"state":{{e}},"refresh_token":{{f}}}
            """);

    /// <summary>Throws the VK error exactly, an empty reply with code 0, or hands back the same response.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task EnsureResult_FollowsTheReplyModel() =>
        await Assert.That(static () => Gen.Select(Texts.Null(), Errors.Null()).SampleAsync(async static ((string? Response, VkError? Error) input) =>
        {
            var reply = new VkReply<string>(input.Response, input.Error);

            if (input.Error is { } error)
            {
                var failure = await Assert.That(reply.EnsureResult).ThrowsExactly<VkApiException>();
                await Assert.That(failure!.ErrorCode).IsEqualTo(error.ErrorCode);
                await Assert.That(failure.Message).IsEqualTo(error.ErrorMsg);
            }
            else if (input.Response is null)
            {
                var failure = await Assert.That(reply.EnsureResult).ThrowsExactly<VkApiException>();
                await Assert.That(failure!.ErrorCode).IsZero();
            }
            else
            {
                await Assert.That(reply.EnsureResult()).IsSameReferenceAs(input.Response);
            }
        })).ThrowsNothing();

    /// <summary>Round-trips a document list reply field by field through the snake case metadata.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task DocumentList_RoundTripsThroughTheJsonContext() =>
        await Assert.That(static () => Gen.Select(Gen.Int, Documents.List[0, MaxItems], Errors.Null()).SampleAsync(async static input =>
        {
            VkReply<VkList<VkDocument>> reply = new(new(input.Item1, input.Item2), input.Item3);

            var read = RoundTrip(reply, VkJsonContext.Default.VkReplyVkListVkDocument);

            await Assert.That(read!.Error).IsEqualTo(input.Item3);
            await Assert.That(read.Response!.Count).IsEqualTo(input.Item1);
            await Assert.That(read.Response.Items).IsEquivalentTo(input.Item2);
        })).ThrowsNothing();

    /// <summary>Round-trips the upload server, saved document, uploaded file and token replies.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task OtherReplies_RoundTripThroughTheJsonContext() =>
        await Assert.That(static () => Gen.Select(Texts, Documents.Null(), Texts.Null(), Texts.Null(), Gen.Long).SampleAsync(async static input =>
        {
            var (text, document, file, other, user) = input;
            VkReply<VkUploadServer> server = new(new(text), null);
            VkReply<VkSavedDocument> saved = new(new(text, document), null);
            VkUploadedFile uploaded = new(file, other);
            VkToken token = new(text, file, user, other);

            var readServer = RoundTrip(server, VkJsonContext.Default.VkReplyVkUploadServer);
            var readSaved = RoundTrip(saved, VkJsonContext.Default.VkReplyVkSavedDocument);
            var readUploaded = RoundTrip(uploaded, VkJsonContext.Default.VkUploadedFile);
            var readToken = RoundTrip(token, VkJsonContext.Default.VkToken);

            await Assert.That(readServer!.Response!.UploadUrl).IsEqualTo(text);
            await Assert.That(readSaved!.Response).IsEqualTo(saved.Response);
            await Assert.That(readUploaded).IsEqualTo(uploaded);
            await Assert.That(readToken).IsEqualTo(token);
        })).ThrowsNothing();

    /// <summary>Writes the VK field names in snake case.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task Serialize_UsesSnakeCaseFieldNames() =>
        await Assert.That(static () => Documents.SampleAsync(async static document =>
        {
            VkReply<VkSavedDocument> reply = new(new("doc", document), new(1, "m"));
            var json = JsonSerializer.Serialize(reply, VkJsonContext.Default.VkReplyVkSavedDocument);

            await Assert.That(json).Contains("\"owner_id\":").And.Contains("\"error_code\":1").And.Contains("\"error_msg\":\"m\"");
        })).ThrowsNothing();

    /// <summary>Reads random bytes with every VK type and either succeeds or throws a <see cref="JsonException"/>.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task Deserialize_RandomBytesThrowOnlyJsonExceptions() =>
        await Assert.That(static () => Gen.Byte.Array[0, MaxBytes].Sample(ReadAll)).ThrowsNothing();

    /// <summary>Reads VK shaped JSON whose values have the wrong kind and either succeeds or throws a <see cref="JsonException"/>.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task Deserialize_WrongKindsThrowOnlyJsonExceptions() =>
        await Assert.That(static () => HostileJson.Select(Encoding.UTF8.GetBytes).Sample(ReadAll)).ThrowsNothing();

    /// <summary>Joins the pieces into one value.</summary>
    /// <param name="pieces">The pieces.</param>
    /// <returns>The joined text.</returns>
    private static string Append(List<string> pieces)
    {
        var builder = new StringBuilder();
        foreach (var piece in pieces)
        {
            _ = builder.Append(piece);
        }

        return builder.ToString();
    }

    /// <summary>Writes a value and reads it back.</summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="value">The value.</param>
    /// <param name="info">The metadata for the type.</param>
    /// <returns>The value that was read back.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static T? RoundTrip<T>(T value, JsonTypeInfo<T> info) => JsonSerializer.Deserialize(JsonSerializer.Serialize(value, info), info);

    /// <summary>Reads the bytes as every VK type. Only a <see cref="JsonException"/> may escape a read.</summary>
    /// <param name="bytes">The bytes.</param>
    private static void ReadAll(byte[] bytes)
    {
        Read(bytes, VkJsonContext.Default.VkReplyVkListVkDocument);
        Read(bytes, VkJsonContext.Default.VkReplyVkUploadServer);
        Read(bytes, VkJsonContext.Default.VkReplyVkSavedDocument);
        Read(bytes, VkJsonContext.Default.VkUploadedFile);
        Read(bytes, VkJsonContext.Default.VkToken);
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
