using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.Json.Serialization;
using CorazonPelican.Core.Idioma;

namespace CorazonPelican.Core.Memoria
{
    [DataContract]
    public sealed class PiezaTallada
    {
        [DataMember(Name = "id"), JsonPropertyName("id")] public string Id { get; set; } = "";
        [DataMember(Name = "motivo"), JsonPropertyName("motivo")] public string Motivo { get; set; } = "";
        [DataMember(Name = "etapa"), JsonPropertyName("etapa")] public int Etapa { get; set; }
        [DataMember(Name = "ultimo_dia"), JsonPropertyName("ultimo_dia")] public int UltimoDia { get; set; }
    }

    /// <summary>Una decisión de hoy solo deja huella tras observar dos frames distintos de talla.</summary>
    public sealed class SesionTalla
    {
        public const string OpcionArchivar = "archivar";
        public const int DiasExhibicionAntesDeArchivar = 2;

        public static readonly IReadOnlyList<string> Motivos = Array.AsReadOnly(new[] { "ola", "hoja", "arco" });
        public static readonly IReadOnlyList<string> Etapas = Array.AsReadOnly(new[] { "bloque", "desbaste", "acabado" });
        private string? eleccion;
        public bool Pendiente => this.eleccion != null;
        private int diaEleccion;
        private int? primerFrame;

        public static string[] Opciones(PiezaTallada? pieza, int dia)
        {
            if (pieza == null) return Motivos.Append("pausar").ToArray();
            if (pieza.Etapa >= 2)
            {
                return dia >= pieza.UltimoDia + DiasExhibicionAntesDeArchivar
                    ? new[] { OpcionArchivar, "pausar" }
                    : Array.Empty<string>();
            }

            if (pieza.UltimoDia >= dia) return Array.Empty<string>();
            return new[] { pieza.Motivo, "pausar" };
        }

        public bool Archivar(EstadoPersonaje estado, int dia, int hora)
        {
            if (estado is null)
            {
                throw new ArgumentNullException(nameof(estado));
            }

            if (estado.Escultura is not { Etapa: >= 2 } pieza)
            {
                return false;
            }

            this.Cancelar();
            estado.EsculturasTerminadas ??= new List<PiezaTallada>();
            estado.EsculturasTerminadas.Add(pieza);
            estado.Escultura = null;
            var diaValido = Math.Max(1, dia);
            var horaValida = Math.Clamp(hora, 600, 2600);
            estado.AgregarEpisodio(
                diaValido,
                horaValida,
                TextosMotor.F("Has guardado tu escultura terminada de {0} y despejado la mesa.", pieza.Motivo),
                0.72);
            return true;
        }

        public void Cancelar()
        {
            this.eleccion = null;
            this.primerFrame = null;
        }

        public void Elegir(string opcion, int dia)
        {
            if (this.diaEleccion == dia && this.eleccion == opcion) return;
            this.Cancelar();
            this.diaEleccion = dia;
            if (opcion != "pausar") this.eleccion = opcion;
        }

        public bool Observar(EstadoPersonaje estado, int dia, int hora, int? frame)
        {
            if (this.eleccion == null) return false;
            if (dia != this.diaEleccion || (frame == null && this.primerFrame.HasValue))
            {
                this.Cancelar();
                return false;
            }
            if (frame == null) return false;
            if (!this.primerFrame.HasValue) this.primerFrame = frame;
            if (this.primerFrame == frame) return false;

            var motivo = this.eleccion;
            this.Cancelar();
            if (!Opciones(estado.Escultura, dia).Contains(motivo)) return false;
            var pieza = estado.Escultura ?? new PiezaTallada { Motivo = motivo, Etapa = -1 };
            var etapa = pieza.Etapa + 1;
            var texto = etapa switch
            {
                0 => TextosMotor.F("Has preparado el bloque para tallar la forma de {0}.", motivo),
                1 => TextosMotor.F("Has desbastado la madera de tu {0}.", motivo),
                _ => TextosMotor.F("Has dado el último corte a tu {0}.", motivo),
            };
            var episodio = estado.AgregarEpisodio(dia, hora, texto, 0.8);
            if (etapa == 0) pieza.Id = $"talla-{episodio.Id}";
            pieza.Etapa = etapa;
            pieza.UltimoDia = dia;
            estado.Escultura = pieza;
            return true;
        }
    }
}
