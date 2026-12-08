using System;
using System.Collections.Generic;
using System.Linq;
using CorazonPelican.Core.Atencion;
using CorazonPelican.Core.Contrato;
using CorazonPelican.Core.Memoria;
using CorazonPelican.Core.Sensorio;

namespace CorazonPelican.Core.Api
{
    /// <summary>
    /// Conecta <see cref="ApiMotor"/> con los motores por personaje del anfitrión:
    /// instantáneas de memoria, escena actual y aplicación atómica de respuestas (ADS §5, CP-213).
    /// </summary>
    public static class CoordinadorApiAnfitrion
    {
        public static void Conectar(
            ApiMotor api,
            Func<string, MotorHabitante?> obtenerMotor,
            Func<string, EstadoPersonaje?> obtenerEstado,
            bool enHiloPrincipal = true,
            Func<string, Observacion?>? observarEnVivo = null)
        {
            if (api is null)
            {
                throw new ArgumentNullException(nameof(api));
            }

            if (obtenerMotor is null)
            {
                throw new ArgumentNullException(nameof(obtenerMotor));
            }

            if (obtenerEstado is null)
            {
                throw new ArgumentNullException(nameof(obtenerEstado));
            }

            api.RegistrarProveedorMemoria(
                personaje =>
                {
                    var motor = obtenerMotor(personaje);
                    if (motor is not null)
                    {
                        motor.Epoca = api.EpocaVigente ?? motor.Epoca;
                        return motor.ConstruirInstantaneaMemoria();
                    }

                    var estado = obtenerEstado(personaje);
                    return estado is null
                        ? null
                        : Consolidacion.ProyectarInstantaneaMemoria(estado, personaje, api.EpocaVigente ?? string.Empty);
                },
                enHiloPrincipal);
            api.RegistrarProveedorEscena(
                personaje =>
                {
                    var motor = obtenerMotor(personaje);
                    if (motor is null)
                    {
                        return null;
                    }

                    motor.Epoca = api.EpocaVigente ?? motor.Epoca;
                    var obs = observarEnVivo?.Invoke(personaje);
                    return motor.ConstruirEscenaActualApi(obs);
                },
                enHiloPrincipal);
            api.RegistrarProveedorResumen(
                () =>
                {
                    var salud = api.ObtenerSalud();
                    var resumenes = new List<ResumenPersonajeApi>();
                    FechaJuegoApi? fechaComun = null;
                    var nightHold = false;
                    var festival = false;

                    foreach (var pid in salud.Personajes)
                    {
                        var motor = obtenerMotor(pid);
                        if (motor is null)
                        {
                            continue;
                        }

                        motor.Epoca = api.EpocaVigente ?? motor.Epoca;
                        resumenes.Add(motor.ConstruirResumenPersonaje());
                        nightHold |= motor.EnNightHold;
                        festival |= motor.EsFestivalHoy;
                        if (fechaComun is null && motor.UltimaObservacion is { } obs)
                        {
                            fechaComun = MotorHabitante.ConstruirFechaJuegoApi(obs.Dia, obs.Hora, obs.Clima, nivelLuz: null);
                        }
                    }

                    var eventosRecientes = api.ObtenerEventos(since: 0, limite: 500).Eventos.TakeLast(10).ToList();
                    return new ResumenMotorApi
                    {
                        Epoca = salud.Epoca,
                        IdiomaInterior = salud.IdiomaInterior,
                        MundoCargado = salud.MundoCargado,
                        Fecha = fechaComun,
                        NightHold = nightHold,
                        Festival = festival,
                        Personajes = resumenes,
                        UltimosEventos = eventosRecientes,
                    };
                },
                enHiloPrincipal);
            api.RegistrarAplicadorPorDefecto((pulso, respuesta) =>
            {
                var motor = obtenerMotor(pulso.Personaje);
                if (motor is null)
                {
                    return ApiMotor.TieneEfectos(respuesta)
                        ? Resultado.Rechazar(new MotivoRechazo(
                            "sin_aplicador",
                            "respuesta",
                            $"no hay ningún motor activo para aplicar la respuesta de «{pulso.Personaje}»"))
                        : new Resultado { Estado = Resultado.Aceptada };
                }

                return motor.AplicarRespuesta(pulso, respuesta);
            });
            api.RegistrarObservadorRespuestaRecibida(personaje =>
            {
                if (!string.IsNullOrWhiteSpace(personaje))
                {
                    obtenerMotor(personaje)?.NotificarRespuestaRecibida();
                }
            });
        }

        public static void Desconectar(ApiMotor api)
        {
            if (api is null)
            {
                throw new ArgumentNullException(nameof(api));
            }

            api.RegistrarProveedorEscena(null);
            api.RegistrarProveedorResumen(null);
            api.RegistrarAplicadorPorDefecto(null);
            api.RegistrarObservadorRespuestaRecibida(null);
        }
    }
}
