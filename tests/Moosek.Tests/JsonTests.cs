using System;
using System.Linq;
using Xunit;

namespace Moosek.Tests
{
    public class SettingsFileTests
    {
        /// <summary>Vale anche per le opzioni che si aggiungeranno: una di un tipo sconosciuto farebbe fallire questa prova, non l'avvio di Moosek.</summary>
        [Fact]
        public void Ogni_opzione_si_salva_e_si_rilegge()
        {
            using var temp = new TempFolder();
            var settings = Settings.Load(temp.File("impostazioni.json"));
            var options = typeof(Settings).GetProperties().Where(p => p.CanWrite).ToList();
            foreach (var option in options)
                option.SetValue(settings, option.PropertyType == typeof(string) ? "è «" + option.Name + "»" : option.PropertyType == typeof(bool) ? !(bool)option.GetValue(settings) : option.PropertyType == typeof(double) ? 12.5
                    : option.PropertyType == typeof(int) ? 7 : (object)new System.Collections.Generic.List<string> { "a", "b" });
            settings.Save();
            var again = Settings.Load(temp.File("impostazioni.json"));
            foreach (var option in options) Assert.Equal(option.GetValue(settings), option.GetValue(again));
        }
    }

    public class JsonTests
    {
        [Fact]
        public void Legge_oggetti_elenchi_numeri_e_caratteri_speciali()
        {
            var j = Json.Parse(" { \"a\" : [1, -2.5e2, true, null, \"x\\n\\\"y\\\" \\u00e8 \\ud83c\\udfb5\"], \"b\": {\"c\": \"d\"}, \"vuoto\": {}, \"nulla\": [] } ");
            Assert.Equal(1, j["a"][0].Number);
            Assert.Equal(-250, j["a"][1].Number);
            Assert.True(j["a"][2].True);
            Assert.True(j["a"][3].IsMissing);
            Assert.Equal("x\n\"y\" è 🎵", j["a"][4].Text);
            Assert.Equal("d", j["b"]["c"].Text);
            Assert.Equal(5, j["a"].Items.Count());
            Assert.Empty(j["nulla"].Items);
        }

        [Fact]
        public void Un_percorso_assente_non_lancia_errori()
        {
            var j = Json.Parse("{\"a\":1}");
            Assert.True(j["x"]["y"][3]["z"].IsMissing);
            Assert.Equal("", j["x"].Text);
            Assert.Equal(0, j["x"].Number);
            Assert.Empty(j["a"].Items);
        }

        [Theory]
        [InlineData("")] [InlineData("{")] [InlineData("[1,")] [InlineData("{\"a\"}")] [InlineData("<html>")] [InlineData("\"abc")]
        [InlineData("[1 2]")] [InlineData("{\"a\":1} x")] [InlineData("\"\\u12\"")] [InlineData("nul")]
        public void Un_testo_rotto_da_FormatException(string text) => Assert.Throws<FormatException>(() => Json.Parse(text));

        [Fact]
        public void Un_annidamento_assurdo_non_fa_cadere_il_programma() =>
            Assert.Throws<FormatException>(() => Json.Parse(new string('[', 100000)));
    }
}
