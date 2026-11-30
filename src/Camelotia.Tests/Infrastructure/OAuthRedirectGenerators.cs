// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.
using System.Buffers;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Web;
using CsCheck;

namespace Camelotia.Tests.Infrastructure;

/// <summary>Generates the hostile query text a browser can hand back to an OAuth sign-in, and checks PKCE bindings.</summary>
public static class OAuthRedirectGenerators
{
    /// <summary>The longest generated value, in pieces.</summary>
    private const int MaxPieces = 12;

    /// <summary>The most key and value pairs one generated query holds.</summary>
    private const int MaxPairs = 6;

    /// <summary>The length of a state or verifier the app generates.</summary>
    private const int StateLength = 43;

    /// <summary>Characters that need percent escaping, plus text outside ASCII.</summary>
    private static readonly string[] Pieces = ["a", "Z", "0", "-", "_", ".", "&", "=", "+", "%", " ", "/", "?", "#", ";", "~", "%41", "é", "中", "😀"];

    /// <summary>The query keys the sign-in reads, plus one it ignores.</summary>
    private static readonly string[] Keys = ["code", "state", "device_id", "error_description", "other"];

    /// <summary>The characters a state may hold.</summary>
    private static readonly SearchValues<char> UrlSafe = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_");

    /// <summary>Gets a generator of values that may be empty and may need escaping.</summary>
    public static Gen<string> Values { get; } = Gen.OneOf(Pieces).List[0, MaxPieces].Select(Append);

    /// <summary>Gets a generator of key and value pairs for any key the sign-in reads.</summary>
    public static Gen<(string Key, string Value)> Pairs { get; } = Gen.Select(Gen.OneOf(Keys), Values);

    /// <summary>Gets a generator of redirect queries with any mix, repeat and order of keys, and no real state.</summary>
    public static Gen<string> Queries { get; } = Pairs.List[0, MaxPairs].Select(ToQuery);

    /// <summary>Formats key and value pairs as a query, escaping the values.</summary>
    /// <param name="pairs">The pairs.</param>
    /// <returns>The query text.</returns>
    public static string ToQuery(IEnumerable<(string Key, string Value)> pairs)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        var parts = new List<string>();
        foreach (var (key, value) in pairs)
        {
            parts.Add($"{key}={Uri.EscapeDataString(value)}");
        }

        return string.Join('&', parts);
    }

    /// <summary>Checks that a sign-in carried a 43 character URL-safe state.</summary>
    /// <param name="signIn">The sign-in page address.</param>
    /// <returns>The state.</returns>
    public static string? StateOf(Uri signIn)
    {
        ArgumentNullException.ThrowIfNull(signIn);
        var state = HttpUtility.ParseQueryString(signIn.Query)["state"];
        return state is { Length: StateLength } && state.AsSpan().IndexOfAnyExcept(UrlSafe) < 0 ? state : null;
    }

    /// <summary>Checks that the verifier hashes, with S256, to the challenge the sign-in page carried.</summary>
    /// <param name="signIn">The sign-in page address.</param>
    /// <param name="verifier">The code verifier posted to the token endpoint.</param>
    /// <returns><see langword="true"/> when the challenge and its method match.</returns>
    public static bool IsBound(Uri signIn, string? verifier)
    {
        ArgumentNullException.ThrowIfNull(signIn);
        var query = HttpUtility.ParseQueryString(signIn.Query);
        return verifier is not null
            && query["code_challenge_method"] == "S256"
            && query["code_challenge"] == Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
    }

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
}
