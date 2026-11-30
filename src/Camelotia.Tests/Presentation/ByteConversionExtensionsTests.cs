// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.
using System.Globalization;
using Camelotia.Presentation.Extensions;
using CsCheck;

namespace Camelotia.Tests.Presentation;

/// <summary>Checks the byte size formatter against a simple numeric model for any size.</summary>
public sealed class ByteConversionExtensionsTests
{
    /// <summary>The step between units.</summary>
    private const int UnitStep = 1000;

    /// <summary>The largest size that still formats as whole bytes.</summary>
    private const int MaxWholeBytes = 999;

    /// <summary>The base of decimal places.</summary>
    private const int DecimalBase = 10;

    /// <summary>The largest number of decimal places the tests ask for.</summary>
    private const int MaxPrecision = 4;

    /// <summary>The largest unit index a long can reach, which is exabytes.</summary>
    private const int MaxPlace = 6;

    /// <summary>The first unit whose boundary can round up from below: bytes below 1000 never round to 1000.</summary>
    private const int FirstRolloverPlace = 2;

    /// <summary>The most decimal places <see cref="Math.Round(double, int)"/> accepts.</summary>
    private const int MaxRoundingDigits = 15;

    /// <summary>The number of value bits to shift away, so sizes cover every magnitude of a long.</summary>
    private const int MaxShift = 63;

    /// <summary>Half of the last decimal place, as a fraction of one.</summary>
    private const decimal Half = 0.5M;

    /// <summary>The unit suffixes, from bytes up.</summary>
    private static readonly string[] Suffixes = ["B", "KB", "MB", "GB", "TB", "PB", "EB"];

    /// <summary>Generates sizes across every magnitude, positive and negative, including the extremes.</summary>
    private static readonly Gen<long> Sizes = Gen.OneOf(
        Gen.Select(Gen.Long, Gen.Int[0, MaxShift], static (value, shift) => value >> shift),
        Gen.OneOf(long.MinValue, long.MaxValue, 0L, 1L, -1L, UnitStep - 1, UnitStep, UnitStep + 1));

    /// <summary>Formats any size to a sign, a number and a known unit, and the text reads back to the size within the rounding error.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task ByteSizeToString_ReadsBackToTheSizeWithinTheRounding() =>
        await Assert.That(static () => Gen.Select(Sizes, Gen.Int[0, MaxPrecision]).SampleAsync(async static ((long Bytes, int Precision) input) =>
        {
            var text = input.Bytes.ByteSizeToString(input.Precision);
            var suffixIndex = FindSuffix(text);
            await Assert.That(suffixIndex).IsGreaterThanOrEqualTo(0);

            var number = decimal.Parse(text[..^Suffixes[suffixIndex].Length], NumberStyles.Float, CultureInfo.InvariantCulture);
            var unit = (decimal)Math.Pow(UnitStep, suffixIndex);
            var tolerance = (Half / (decimal)Math.Pow(DecimalBase, input.Precision) * unit) + 1M;

            await Assert.That(Math.Sign(number)).IsEqualTo(Math.Sign(input.Bytes));
            await Assert.That(Math.Abs((number * unit) - input.Bytes)).IsLessThanOrEqualTo(tolerance);
            await Assert.That(Math.Abs(number)).IsLessThan(UnitStep);
        })).ThrowsNothing();

    /// <summary>Formats a size just under a unit boundary as one of the next unit instead of 1000 of the lower one.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task ByteSizeToString_RollsOverAtTheBoundary() =>
        await Assert.That(static () => Gen.Int[FirstRolloverPlace, MaxPlace].SampleAsync(async static place =>
        {
            var boundary = (long)Math.Pow(UnitStep, place);

            await Assert.That((boundary - 1).ByteSizeToString(0)).IsEqualTo($"1{Suffixes[place]}");
            await Assert.That((-(boundary - 1)).ByteSizeToString(0)).IsEqualTo($"-1{Suffixes[place]}");
        })).ThrowsNothing();

    /// <summary>Formats with a precision from 0 to 15 and throws only <see cref="ArgumentOutOfRangeException"/> for any other.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task ByteSizeToString_RejectsOnlyPrecisionsOutsideTheRoundingRange() =>
        await Assert.That(static () => Gen.Select(Sizes, Gen.Int).SampleAsync(async static ((long Bytes, int Precision) input) =>
        {
            if (input.Bytes == 0 || input.Precision is >= 0 and <= MaxRoundingDigits)
            {
                await Assert.That(input.Bytes.ByteSizeToString(input.Precision)).IsNotEmpty();
            }
            else
            {
                _ = await Assert.That(() => input.Bytes.ByteSizeToString(input.Precision)).ThrowsExactly<ArgumentOutOfRangeException>();
            }
        })).ThrowsNothing();

    /// <summary>Formats every exact power of the unit step as one of that unit.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task ByteSizeToString_FormatsExactUnitsAsOne() =>
        await Assert.That(static () => Gen.Int[1, MaxPlace].SampleAsync(async static place =>
        {
            var bytes = (long)Math.Pow(UnitStep, place);

            await Assert.That(bytes.ByteSizeToString()).IsEqualTo($"1{Suffixes[place]}");
            await Assert.That((-bytes).ByteSizeToString()).IsEqualTo($"-1{Suffixes[place]}");
        })).ThrowsNothing();

    /// <summary>Formats sizes below one unit step as whole bytes, whatever the precision.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task ByteSizeToString_FormatsSmallSizesAsBytes() =>
        await Assert.That(static () => Gen.Select(Gen.Int[-MaxWholeBytes, MaxWholeBytes], Gen.Int[0, MaxPrecision]).SampleAsync(async static ((int Bytes, int Precision) input) =>
            await Assert.That(((long)input.Bytes).ByteSizeToString(input.Precision)).IsEqualTo($"{input.Bytes.ToString(CultureInfo.InvariantCulture)}B"))).ThrowsNothing();

    /// <summary>Finds the unit a formatted size ends with.</summary>
    /// <param name="text">The formatted size.</param>
    /// <returns>The index into <see cref="Suffixes"/>, or -1 when no unit matches.</returns>
    private static int FindSuffix(string text)
    {
        // A longer suffix such as KB also ends in B, so the character before the suffix must be a digit.
        for (var i = 0; i < Suffixes.Length; i++)
        {
            var start = text.Length - Suffixes[i].Length;
            if (start > 0 && text.EndsWith(Suffixes[i], StringComparison.Ordinal) && char.IsAsciiDigit(text[start - 1]))
            {
                return i;
            }
        }

        return -1;
    }
}
