using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Threading;

namespace CorazonPelican.Core.Idioma
{
    /// <summary>
    /// Tabla de traducción de un idioma derivado: la clave es el literal español (fuente normativa,
    /// AGENTS.md §1) y el valor su traducción. Las claves de formato usan <c>{0}</c>, <c>{1}</c>…
    /// Un literal sin traducción cae al español.
    /// </summary>
    public sealed class TablaTextos
    {
        public static readonly TablaTextos Espanol = new("es", new Dictionary<string, string>(StringComparer.Ordinal));

        private readonly IReadOnlyDictionary<string, string> traducciones;

        public TablaTextos(string idioma, IReadOnlyDictionary<string, string> traducciones)
        {
            this.Idioma = string.IsNullOrWhiteSpace(idioma) ? "es" : idioma.Trim().ToLowerInvariant();
            this.traducciones = traducciones ?? throw new ArgumentNullException(nameof(traducciones));
        }

        public string Idioma { get; }

        public IReadOnlyDictionary<string, string> Traducciones => this.traducciones;

        public static TablaTextos DesdeJson(string idioma, string json)
        {
            var dic = JsonSerializer.Deserialize<Dictionary<string, string>>(json)
                ?? new Dictionary<string, string>();
            return new TablaTextos(idioma, new Dictionary<string, string>(dic, StringComparer.Ordinal));
        }

        public string T(string espanol)
            => this.traducciones.TryGetValue(espanol, out var traducido) && !string.IsNullOrWhiteSpace(traducido)
                ? traducido
                : espanol;

        public string F(string formatoEspanol, params object?[] argumentos)
            => string.Format(CultureInfo.InvariantCulture, this.T(formatoEspanol), argumentos);
    }

    /// <summary>
    /// Literales del motor que llegan a la escena, al búfer, al diario o al jugador. Por defecto en
    /// español; el mod busca el idioma del juego del anfitrión en
    /// <c>assets/i18n/motor.&lt;idioma&gt;.json</c>. Los mensajes de validación y los logs no pasan por aquí.
    /// </summary>
    public static class TextosMotor
    {
        private static readonly AsyncLocal<TablaTextos?> ambitoLocal = new();
        private static TablaTextos actual = TablaTextos.Espanol;

        public static TablaTextos Actual => ambitoLocal.Value ?? actual;

        public static string Idioma => Actual.Idioma;

        public static void Configurar(TablaTextos tabla) => actual = tabla ?? TablaTextos.Espanol;

        public static void Restablecer() => actual = TablaTextos.Espanol;

        /// <summary>Aplica una tabla de textos únicamente al flujo de ejecución actual (aislamiento en pruebas paralelas).</summary>
        public static IDisposable UsarEnAmbito(TablaTextos tabla)
        {
            var anterior = ambitoLocal.Value;
            ambitoLocal.Value = tabla ?? TablaTextos.Espanol;
            return new AmbitoTextos(anterior);
        }

        public static string T(string espanol) => Actual.T(espanol);

        public static string F(string formatoEspanol, params object?[] argumentos) => Actual.F(formatoEspanol, argumentos);

        private sealed class AmbitoTextos : IDisposable
        {
            private readonly TablaTextos? anterior;
            private bool liberado;

            public AmbitoTextos(TablaTextos? anterior) => this.anterior = anterior;

            public void Dispose()
            {
                if (this.liberado)
                {
                    return;
                }

                this.liberado = true;
                ambitoLocal.Value = this.anterior;
            }
        }
    }
}
