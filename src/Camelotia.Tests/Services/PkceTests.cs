// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.
using System.Buffers;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Camelotia.Services.Apis;
using CsCheck;

namespace Camelotia.Tests.Services;

/// <summary>Checks the PKCE value generators against RFC 7636.</summary>
public sealed class PkceTests
{
    /// <summary>The length of a base64url encoded 32 byte value, which is also the minimum verifier length in RFC 7636.</summary>
    private const int EncodedLength = 43;

    /// <summary>The longest verifier the tests generate.</summary>
    private const int MaxVerifierLength = 128;

    /// <summary>The characters RFC 7636 allows in a code verifier.</summary>
    private const string UnreservedCharacters = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~";

    /// <summary>The characters base64url must never use.</summary>
    private static readonly SearchValues<char> Base64Specials = SearchValues.Create("+/=");

    /// <summary>The characters base64url may use.</summary>
    private static readonly SearchValues<char> UrlSafe = SearchValues.Create(UnreservedCharacters);

    /// <summary>Generates code verifiers.</summary>
    private static readonly Gen<string> Verifiers = Gen.String[Gen.Char[UnreservedCharacters], 1, MaxVerifierLength];

    /// <summary>Creates URL-safe random strings of the length RFC 7636 asks for, without repeats.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task CreateRandomString_IsUrlSafeAndLongEnough() =>
        await Assert.That(static () => Gen.Const(0).SampleAsync(async static _ =>
        {
            var first = Pkce.CreateRandomString();
            var second = Pkce.CreateRandomString();

            await Assert.That(first.Length).IsEqualTo(EncodedLength);
            await Assert.That(first.AsSpan().IndexOfAnyExcept(UrlSafe)).IsEqualTo(-1);
            await Assert.That(first).IsNotEqualTo(second);
        })).ThrowsNothing();

    /// <summary>Derives a challenge that is the base64url SHA-256 of any verifier, and the same challenge for the same verifier.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task CreateChallenge_IsTheUnpaddedUrlSafeHashOfTheVerifier() =>
        await Assert.That(static () => Verifiers.SampleAsync(async static verifier =>
        {
            var challenge = Pkce.CreateChallenge(verifier);

            await Assert.That(challenge).IsEqualTo(Pkce.CreateChallenge(verifier));
            await Assert.That(challenge.Length).IsEqualTo(EncodedLength);
            await Assert.That(challenge.AsSpan().IndexOfAny(Base64Specials)).IsEqualTo(-1);
            await Assert.That(Base64Url.DecodeFromChars(challenge)).IsEquivalentTo(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        })).ThrowsNothing();

    /// <summary>Derives different challenges for different verifiers.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task CreateChallenge_SeparatesDifferentVerifiers() =>
        await Assert.That(static () => Gen.Select(Verifiers, Verifiers)
            .Where(static pair => pair.Item1 != pair.Item2)
            .SampleAsync(async static ((string Left, string Right) pair) =>
                await Assert.That(Pkce.CreateChallenge(pair.Left)).IsNotEqualTo(Pkce.CreateChallenge(pair.Right)))).ThrowsNothing();
}
