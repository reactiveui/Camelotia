// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;

namespace Camelotia.Tests.Infrastructure;

/// <summary>Generates server paths made of known segments, so tests can compare a provider with a model.</summary>
public static class PathGenerators
{
    /// <summary>The most segments one generated path holds.</summary>
    private const int MaxSegments = 5;

    /// <summary>The separators a path needs: one before each segment after the first, plus a leading and a trailing one.</summary>
    private const int JoinerCount = MaxSegments + 1;

    /// <summary>The slash character.</summary>
    private const string Slash = "/";

    /// <summary>The segment names, which never hold a separator.</summary>
    private static readonly string[] Names = ["a", "b", "docs", "é", "x y", "c.d", "日本", "disk:"];

    /// <summary>Plain ASCII segment names.</summary>
    private static readonly string[] SafeNames = ["a", "b", "docs", "x.y", "c_d", "repo"];

    /// <summary>The separators that mix forward slashes, repeats and backslashes.</summary>
    private static readonly string[] MixedSeparators = [Slash, "//", "\\", "/\\", "\\\\"];

    /// <summary>The separators that only use forward slashes.</summary>
    private static readonly string[] SlashSeparators = [Slash, "//", "///"];

    /// <summary>Gets a generator of paths that mix forward and backward slashes, with the segments they were built from.</summary>
    public static Gen<(List<string> Segments, string Path)> MixedPaths { get; } = Create(Names, MixedSeparators);

    /// <summary>Gets a generator of paths that only use forward slashes, with the segments they were built from.</summary>
    public static Gen<(List<string> Segments, string Path)> SlashPaths { get; } = Create(Names, SlashSeparators);

    /// <summary>Gets a generator of mixed-separator paths whose segments are plain ASCII names, which a repository host accepts.</summary>
    public static Gen<(List<string> Segments, string Path)> SafeMixedPaths { get; } = Create(SafeNames, MixedSeparators);

    /// <summary>Gets a generator of entry names that hold no separator.</summary>
    public static Gen<string> EntryNames { get; } = Gen.OneOf(Names);

    /// <summary>Creates a generator of paths over a set of separators.</summary>
    /// <param name="names">The segment names to choose from.</param>
    /// <param name="separators">The separators to choose from.</param>
    /// <returns>The generator.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Gen<(List<string> Segments, string Path)> Create(string[] names, string[] separators) =>
        Gen.Select(Gen.OneOf(names).List[0, MaxSegments], Gen.OneOf(separators).List[JoinerCount, JoinerCount], Gen.Bool, Gen.Bool)
            .Select(static (segments, joiners, leading, trailing) => (segments, Build(segments, joiners, leading, trailing)));

    /// <summary>Joins segments with the given separators.</summary>
    /// <param name="segments">The segments.</param>
    /// <param name="joiners">The separators to use, in order.</param>
    /// <param name="leading">Whether to start with a separator.</param>
    /// <param name="trailing">Whether to end with a separator.</param>
    /// <returns>The path.</returns>
    private static string Build(List<string> segments, List<string> joiners, bool leading, bool trailing)
    {
        var builder = new StringBuilder();
        if (leading)
        {
            _ = builder.Append(joiners[0]);
        }

        for (var i = 0; i < segments.Count; i++)
        {
            _ = builder.Append(i > 0 ? joiners[i] : string.Empty).Append(segments[i]);
        }

        if (trailing)
        {
            _ = builder.Append(joiners[^1]);
        }

        return builder.ToString();
    }
}
