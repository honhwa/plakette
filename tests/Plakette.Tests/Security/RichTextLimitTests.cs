// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Text;
using Plakette.Core.Rendering;

namespace Plakette.Tests.Security;

/// <summary>SEC-024: Viele gleich formatierte Gruppen im RTF werden in linearer Zeit zusammengefasst.</summary>
public sealed class RichTextLimitTests
{
    [Fact]
    public void Viele_Gruppen_gleichen_Formats_sind_schnell_und_ergeben_einen_Lauf()
    {
        const int groups = 400_000;
        var rtf = new StringBuilder(@"{\rtf1 ");
        for (int i = 0; i < groups; i++) rtf.Append("{a}");
        rtf.Append('}');
        var watch = Stopwatch.StartNew();
        var paragraphs = RtfReader.Read(rtf.ToString());
        watch.Stop();
        var run = Assert.Single(Assert.Single(paragraphs).Runs);
        Assert.Equal(groups, run.Text.Length);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), watch.Elapsed.ToString());
    }
}
