using System;
using System.Collections.Generic;
using System.Linq;
using Moosek.Library;
using Xunit;

namespace Moosek.Tests
{
    public class PlaylistRulesTests
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        private static readonly Track[] Tracks = { T("a", "Rock", 1991, 400), T("b", "Post-Rock", 1999, 10), T("c", "Pop; Rock", 2004, 20), T("d", "Rockabilly", 1995, 5), T("e", "", 0, 1) };

        private static Track T(string name, string genre, int year, int daysAgo) =>
            new Track(@"C:\" + name + ".mp3") { Title = name, Artist = name, Genre = genre, Year = year, Added = Now.AddDays(-daysAgo).Ticks };

        private static (int, DateTime) Heard(Track track) => track.Title == "a" ? (2, Now) : track.Title == "c" ? (7, Now.AddDays(-9)) : (0, DateTime.MinValue);

        [Theory]
        [InlineData("genere=Rock", "abc")]           // rockabilly è un'altra parola
        [InlineData("genere=post%20rock", "b")]
        [InlineData("dal=1990;al=1999", "abd")]
        [InlineData("dal=1999;al=1990", "abd")]      // scritti al contrario
        [InlineData("al=1995", "ad")]                // chi non ha l'anno non è di prima
        [InlineData("genere=Rock;ascolti=mai", "b")]
        [InlineData("ascolti=qualche;ordine=ascolti", "ca")]
        [InlineData("aggiunti=30;ordine=aggiunti", "edbc")]
        [InlineData("aggiunti=30;ordine=aggiunti;limite=2", "ed")]
        public void Le_regole_scelgono_i_brani(string text, string expected) =>
            Assert.Equal(expected, string.Concat(PlaylistRules.Parse(text)!.Apply(Tracks, Heard, Now).Select(t => t.Title)));

        [Fact]
        public void A_caso_vuol_dire_un_ordine_nuovo_ogni_giorno_e_fermo_nella_giornata()
        {
            var many = Enumerable.Range(0, 40).Select(i => T("n" + i, "Rock", 2000, 1)).ToList();
            var rules = PlaylistRules.Parse("genere=Rock;ordine=caso")!;
            List<string> On(DateTime when) => rules.Apply(many, Heard, when).Select(t => t.Title).ToList();
            Assert.Equal(On(Now), On(Now.AddMinutes(5)));
            Assert.NotEqual(On(Now), On(Now.AddDays(1)));
            Assert.Equal(On(Now).OrderBy(t => t), On(Now.AddDays(1)).OrderBy(t => t));
        }

        [Theory]
        [InlineData("genere=R%26B%3B%20Soul;dal=1990;al=1999;ascolti=mai;aggiunti=30;ordine=caso;limite=50")]
        [InlineData("dal=1980;ordine=artista")]
        public void Si_scrivono_e_si_rileggono(string text) => Assert.Equal(text, PlaylistRules.Parse(text)!.ToString());

        [Fact]
        public void Cio_che_non_si_capisce_non_conta()
        {
            Assert.Null(PlaylistRules.Parse(""));
            Assert.Null(PlaylistRules.Parse("ciao"));
            Assert.Equal("dal=1990;ordine=artista", PlaylistRules.Parse("dal=1990;al=boh;ascolti=forse;ordine=strano;futuro=1;limite=-3")!.ToString());
        }

        [Theory]
        [InlineData("genere=Rock;dal=1990;al=1999;ascolti=mai", "Rock, anni 90, mai ascoltati")]
        [InlineData("dal=1994;al=1994", "Del 1994")] [InlineData("al=1970", "Fino al 1970")] [InlineData("dal=1994;al=1997", "Dal 1994 al 1997")] [InlineData("aggiunti=30", "Aggiunti da poco")]
        public void Il_nome_lo_suggeriscono_le_regole(string text, string expected) => Assert.Equal(expected, PlaylistRules.Parse(text)!.Describe());
    }
}
