using Microsoft.EntityFrameworkCore;
using Naideth.Central.Dominio.Hoteles;
using Naideth.Traslados.Aplicacion.AppLoggers.Interfaces;
using Naideth.Traslados.Aplicacion.Busquedas.DTO.Rq;
using Naideth.Traslados.Aplicacion.Busquedas.DTO.Rs;
using Naideth.Traslados.Aplicacion.Cancelaciones.DTO;
using Naideth.Traslados.Aplicacion.Cancelaciones.DTO.Rs;
using Naideth.Traslados.Aplicacion.Componentes.Foundtrip.Interfaces;
using Naideth.Traslados.Aplicacion.Comunes.DTO.Rq;
using Naideth.Traslados.Aplicacion.Comunes.DTO.Rs;
using Naideth.Traslados.Aplicacion.ConexionesExternas.DTO;
using Naideth.Traslados.Aplicacion.ConexionesExternas.Interfaces;
using Naideth.Traslados.Aplicacion.PreReservas.DTO.Rq;
using Naideth.Traslados.Aplicacion.PreReservas.DTO.Rs;
using Naideth.Traslados.Aplicacion.Reservas.DTO.Rq;
using Naideth.Traslados.Aplicacion.Reservas.DTO.Rs;
using Naideth.Traslados.Dominio.Busquedas;
using Naideth.Traslados.Dominio.Estados;
using Naideth.Traslados.Dominio.Trayectos;
using Naideth.Traslados.Infrastructura.AccesoDatos.interfaces;
using Naideth.Traslados.Infrastructura.Foundtrip.Models.Rq;
using Naideth.Traslados.Infrastructura.Foundtrip.Models.Rs;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Naideth.Traslados.Infrastructura.Foundtrip
{
    internal class FoundtripRepositorio : IFoundtripRepositorio
    {
        private readonly IApplicationDbContext _context;
        private readonly IConexionesExternasRepositorio _conexionesExternasRepositorio;
        private readonly IAppLoggerServicio _logger;

        private const string CategoriaTraslado = "Traslado";
        private const string TipoAdulto = "ADT";
        private const string TipoNino = "CHD";
        private const string TipoInfante = "INF";
        private const string RutaBusqueda = "/api/service/transfers";
        private const string RutaValidacion = "/api/validation/transfers";
        private const string RutaReserva = "/api/register/reservation/transfer";
        private const string RutaCancelacion = "/api/service/transfers/cancelation";
        private const string MonedaDolar = "USD";
        private const int TimeOutSegundos = 60;
        private const int LongitudMaximaLog = 8000;

        private static readonly JsonSerializerOptions OpcionesJson = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        };

        private static readonly JsonSerializerOptions OpcionesJsonPeticion = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        public FoundtripRepositorio(IApplicationDbContext context, IConexionesExternasRepositorio conexionesExternasRepositorio, IAppLoggerServicio logger)
        {
            _context = context;
            _conexionesExternasRepositorio = conexionesExternasRepositorio;
            _logger = logger;
        }

        public async Task<ResponseDTO> BusquedaAsync(Busqueda peticion, IntegracionDTO credencial, FiltroRequestDTO? filtros, CancellationToken TokenCancelacion)
        {
            const string evento = "Busqueda";
            var idBusqueda = peticion.IdBusqueda;

            if (credencial == null)
                return new ResponseDTO(Estado.ERROR, null);

            var stopwatchTotal = Stopwatch.StartNew();

            try
            {
                if (peticion.Trayectos == null || peticion.Trayectos.Count == 0)
                {
                    _logger.ErrorLog(peticion.Referencia, idBusqueda, evento, credencial.codigo, "Foundtrip requiere al menos un trayecto para la busqueda.");
                    return new ResponseDTO(Estado.ERROR, null);
                }

                // Cada grupo de trayectos se procesa como una busqueda independiente;
                // las disponibilidades se consolidan al final.
                var todasLasDisponibilidades = new List<DisponibilidadDTO>();
                var algunGrupoProcesado = false;

                foreach (var grupoTrayectos in peticion.ObtenerGrupos())
                {
                    var numeroGrupo = grupoTrayectos[0].Grupo;

                    try
                    {
                        var rq = await ObjetoPeticionBusquedaAsync(peticion, grupoTrayectos, credencial, TokenCancelacion).ConfigureAwait(false);
                        if (rq == null)
                        {
                            _logger.ErrorLog(peticion.Referencia, idBusqueda, evento, credencial.codigo, $"Foundtrip: no fue posible construir la peticion de busqueda del grupo {numeroGrupo}.");
                            continue;
                        }

                        var dataJson = JsonSerializer.Serialize(rq, OpcionesJsonPeticion);
                        var url = $"{credencial.EndPoint.TrimEnd('/')}{RutaBusqueda}";

                        _logger.FinPeticionGds(peticion.Referencia, idBusqueda, evento, credencial.codigo, 0, $"Inicio Peticion Foundtrip BUSQUEDA (grupo {numeroGrupo}) = {dataJson}");

                        var respuesta = await EjecutarPeticionAsync(idBusqueda, peticion.Referencia, dataJson, url, "POST", credencial, TokenCancelacion).ConfigureAwait(false);

                        if (respuesta == null || respuesta.Status == false || respuesta.Ex != null)
                        {
                            var error = respuesta?.Ex?.Message ?? "Sin respuesta del proveedor";
                            _logger.ErrorLog(peticion.Referencia, idBusqueda, evento, credencial.codigo, $"Foundtrip grupo {numeroGrupo}: {error}");
                            continue;
                        }

                        _logger.FinPeticionGds(peticion.Referencia, idBusqueda, evento, credencial.codigo, stopwatchTotal.Elapsed.TotalSeconds, $"Fin Peticion Foundtrip BUSQUEDA (grupo {numeroGrupo}) = {Truncar(respuesta.Data?.ToString())}");

                        var disponibilidades = await ProcesarRespuestaBusquedaAsync(respuesta.Data?.ToString(), peticion, grupoTrayectos, credencial).ConfigureAwait(false);
                        if (disponibilidades == null)
                        {
                            _logger.ErrorLog(peticion.Referencia, idBusqueda, evento, credencial.codigo, $"Foundtrip grupo {numeroGrupo}: no fue posible interpretar la respuesta.");
                            continue;
                        }

                        algunGrupoProcesado = true;
                        todasLasDisponibilidades.AddRange(disponibilidades);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        _logger.ErrorLog(peticion.Referencia, idBusqueda, evento, credencial.codigo, $"Foundtrip grupo {numeroGrupo}: {ex.Message}");
                    }
                }

                if (!algunGrupoProcesado)
                {
                    _logger.ErrorLog(peticion.Referencia, idBusqueda, evento, credencial.codigo, "Foundtrip: ninguno de los grupos de la busqueda pudo procesarse.");
                    return new ResponseDTO(Estado.ERROR, null);
                }

                stopwatchTotal.Stop();
                _logger.Respuesta(peticion.Referencia, idBusqueda, evento, stopwatchTotal.Elapsed.TotalSeconds, todasLasDisponibilidades.Count);

                return new ResponseDTO(Estado.OK, new DisponibilidadesDTO(credencial.CodigoIntegrador, credencial.nombre, todasLasDisponibilidades));
            }
            catch (OperationCanceledException)
            {
                return new ResponseDTO(Estado.ERROR, null);
            }
            catch (Exception ex)
            {
                _logger.ErrorLog(peticion.Referencia, idBusqueda, evento, credencial.codigo, ex.Message);
                return new ResponseDTO(Estado.ERROR, null);
            }
        }

        public async Task<PreReservaResponseDTO> PreReservaAsync(PreReservaDTO peticion, Busqueda busqueda, IntegracionDTO credencial, DisponibilidadDTO disponibilidadSeleccionada, CancellationToken TokenCancelacion)
        {
            const string evento = "PreReserva";
            var idBusqueda = busqueda.IdBusqueda;

            if (credencial == null)
                return new PreReservaResponseDTO(Estado.ERROR, null);

            var tarifaSeleccionada = disponibilidadSeleccionada?.Tarifas?.FirstOrDefault();

            if (tarifaSeleccionada == null)
            {
                _logger.ErrorLog(busqueda.Referencia, idBusqueda, evento, credencial.codigo, "Foundtrip requiere una tarifa seleccionada para la validacion.");
                return new PreReservaResponseDTO(Estado.ERROR, null);
            }

            var stopwatchTotal = Stopwatch.StartNew();

            try
            {
                var rq = ObjetoPeticionValidacion(busqueda, credencial, disponibilidadSeleccionada);
                if (rq == null)
                    return new PreReservaResponseDTO(Estado.ERROR, null);

                var dataJson = JsonSerializer.Serialize(rq, OpcionesJsonPeticion);
                var url = $"{credencial.EndPoint.TrimEnd('/')}{RutaValidacion}";

                _logger.FinPeticionGds(busqueda.Referencia, idBusqueda, evento, credencial.codigo, 0, $"Inicio Peticion Foundtrip VALIDACION = {dataJson}");

                var respuesta = await EjecutarPeticionAsync(idBusqueda, busqueda.Referencia, dataJson, url, "POST", credencial, TokenCancelacion).ConfigureAwait(false);

                if (respuesta == null || respuesta.Status == false || respuesta.Ex != null)
                {
                    var error = respuesta?.Ex?.Message ?? "Sin respuesta del proveedor";
                    _logger.ErrorLog(busqueda.Referencia, idBusqueda, evento, credencial.codigo, error);
                    return new PreReservaResponseDTO(Estado.ERROR, null);
                }

                _logger.FinPeticionGds(busqueda.Referencia, idBusqueda, evento, credencial.codigo, stopwatchTotal.Elapsed.TotalSeconds, $"Fin Peticion Foundtrip VALIDACION = {Truncar(respuesta.Data?.ToString())}");

                var disponibilidad = ProcesarRespuestaValidacion(respuesta.Data?.ToString(), disponibilidadSeleccionada, tarifaSeleccionada, busqueda, credencial);

                if (disponibilidad == null)
                {
                    _logger.ErrorLog(busqueda.Referencia, idBusqueda, evento, credencial.codigo, "No fue posible interpretar la respuesta de la validacion de Foundtrip.");
                    return new PreReservaResponseDTO(Estado.ERROR, null);
                }

                stopwatchTotal.Stop();
                _logger.Respuesta(busqueda.Referencia, idBusqueda, evento, stopwatchTotal.Elapsed.TotalSeconds, 1);

                return new PreReservaResponseDTO(Estado.OK, new DisponibilidadesDTO(credencial.CodigoIntegrador, credencial.nombre, new List<DisponibilidadDTO> { disponibilidad }));
            }
            catch (OperationCanceledException)
            {
                return new PreReservaResponseDTO(Estado.ERROR, null);
            }
            catch (Exception ex)
            {
                _logger.ErrorLog(busqueda.Referencia, idBusqueda, evento, credencial.codigo, ex.Message);
                return new PreReservaResponseDTO(Estado.ERROR, null);
            }
            finally
            {
                stopwatchTotal.Stop();
            }
        }

        public async Task<ReservaResponseDTO> ReservaAsync(ReservaDTO peticion, Busqueda busqueda, IntegracionDTO credencial, DisponibilidadDTO disponibilidadSeleccionada, CancellationToken TokenCancelacion)
        {
            const string evento = "Reserva";
            var idPreReserva = peticion.IdPreReserva;

            if (credencial == null)
                return new ReservaResponseDTO(Estado.ERROR, string.Empty, null);

            var tarifaSeleccionada = disponibilidadSeleccionada?.Tarifas?.FirstOrDefault();
            if (tarifaSeleccionada == null || string.IsNullOrWhiteSpace(tarifaSeleccionada.Id))
            {
                _logger.ErrorLog(busqueda.Referencia, idPreReserva, evento, credencial.codigo, "Foundtrip requiere una tarifa seleccionada para la reserva.");
                return new ReservaResponseDTO(Estado.ERROR, string.Empty, null);
            }

            var stopwatchTotal = Stopwatch.StartNew();

            try
            {
                var rq = ObjetoPeticionReserva(peticion, busqueda, credencial, disponibilidadSeleccionada, tarifaSeleccionada);
                if (rq == null)
                    return new ReservaResponseDTO(Estado.ERROR, string.Empty, null);

                var dataJson = JsonSerializer.Serialize(rq, OpcionesJsonPeticion);
                var url = $"{credencial.EndPoint.TrimEnd('/')}{RutaReserva}";

                _logger.FinPeticionGds(busqueda.Referencia, idPreReserva, evento, credencial.codigo, 0, $"Inicio Peticion Foundtrip RESERVA = {dataJson}");

                var respuesta = await EjecutarPeticionAsync(idPreReserva, busqueda.Referencia, dataJson, url, "POST", credencial, TokenCancelacion).ConfigureAwait(false);

                if (respuesta == null || respuesta.Status == false || respuesta.Ex != null)
                {
                    var error = respuesta?.Ex?.Message ?? "Sin respuesta del proveedor";
                    _logger.ErrorLog(busqueda.Referencia, idPreReserva, evento, credencial.codigo, error);
                    return new ReservaResponseDTO(Estado.ERROR, string.Empty, null);
                }

                _logger.FinPeticionGds(busqueda.Referencia, idPreReserva, evento, credencial.codigo, stopwatchTotal.Elapsed.TotalSeconds, $"Fin Peticion Foundtrip RESERVA = {Truncar(respuesta.Data?.ToString())}");

                string? jsonRespuesta = respuesta.Data?.ToString();
                var (localizador, precioReserva, errorReserva) = ProcesarRespuestaReserva(jsonRespuesta, disponibilidadSeleccionada, credencial);
                if (string.IsNullOrEmpty(localizador))
                {
                    _logger.ErrorLog(busqueda.Referencia, idPreReserva, evento, credencial.codigo, errorReserva ?? "No fue posible determinar el localizador en la respuesta de reserva de Foundtrip.");
                    return new ReservaResponseDTO(Estado.ERROR, string.Empty, null);
                }

                stopwatchTotal.Stop();
                _logger.Respuesta(busqueda.Referencia, idPreReserva, evento, stopwatchTotal.Elapsed.TotalSeconds, 1);

                return new ReservaResponseDTO(Estado.OK, localizador, precioReserva);
            }
            catch (OperationCanceledException)
            {
                return new ReservaResponseDTO(Estado.ERROR, string.Empty, null);
            }
            catch (Exception ex)
            {
                _logger.ErrorLog(busqueda.Referencia, idPreReserva, evento, credencial.codigo, ex.Message);
                return new ReservaResponseDTO(Estado.ERROR, string.Empty, null);
            }
            finally
            {
                stopwatchTotal.Stop();
            }
        }

        public async Task<CancelacionResponseDTO> CancelacionAsync(CancelacionDTO peticion, IntegracionDTO credencial, CancellationToken TokenCancelacion)
        {
            const string evento = "Cancelacion";

            if (credencial == null)
                return new CancelacionResponseDTO(Estado.ERROR, peticion.Source, peticion.Localizador, "Error Credenciales");

            if (string.IsNullOrWhiteSpace(peticion.Localizador))
            {
                _logger.ErrorLog(peticion.Localizador, Guid.Empty, evento, credencial.codigo, "Foundtrip: no se recibio localizador (nro_referencia) para cancelar.");
                return new CancelacionResponseDTO(Estado.ERROR, peticion.Source, peticion.Localizador, "Localizador no disponible");
            }

            var tokenAgencia = credencial.Clave;
            if (string.IsNullOrWhiteSpace(tokenAgencia))
            {
                _logger.ErrorLog(peticion.Localizador, Guid.Empty, evento, credencial.codigo, "Foundtrip: no se encontro la credencial TokenAgencia.");
                return new CancelacionResponseDTO(Estado.ERROR, peticion.Source, peticion.Localizador, "Error Credenciales");
            }

            var stopwatchTotal = Stopwatch.StartNew();

            try
            {
                var rq = new CancelacionRq
                {
                    TokenAgencia = tokenAgencia,
                    Nombre = ValorONull(peticion.Nombre) ?? ValorONull(ObtenerCredencial(credencial, "Nombre")),
                    Apellido = ValorONull(peticion.Apellido) ?? ValorONull(ObtenerCredencial(credencial, "Apellido")),
                    Email = ObtenerCredencial(credencial, "Email"),
                    NroReferencia = peticion.Localizador,
                    IdServicio = ValorONull(peticion.IdServicio)
                };

                var dataJson = JsonSerializer.Serialize(rq, OpcionesJsonPeticion);
                var url = $"{credencial.EndPoint.TrimEnd('/')}{RutaCancelacion}";

                _logger.FinPeticionGds(peticion.Localizador, Guid.Empty, evento, credencial.codigo, 0, $"Inicio Peticion Foundtrip CANCELACION = {dataJson}");

                var respuesta = await EjecutarPeticionAsync(Guid.Empty, peticion.Localizador, dataJson, url, "POST", credencial, TokenCancelacion).ConfigureAwait(false);

                if (respuesta == null || respuesta.Status == false || respuesta.Ex != null)
                {
                    var error = respuesta?.Ex?.Message ?? "Sin respuesta del proveedor";
                    _logger.ErrorLog(peticion.Localizador, Guid.Empty, evento, credencial.codigo, error);
                    return new CancelacionResponseDTO(Estado.ERROR, peticion.Source, peticion.Localizador, "Error");
                }

                _logger.FinPeticionGds(peticion.Localizador, Guid.Empty, evento, credencial.codigo, stopwatchTotal.Elapsed.TotalSeconds, $"Fin Peticion Foundtrip CANCELACION = {Truncar(respuesta.Data?.ToString())}");

                string? jsonRespuesta = respuesta.Data?.ToString();
                var (mensaje, errorProceso) = ProcesarRespuestaCancelacion(jsonRespuesta);
                if (errorProceso != null)
                {
                    _logger.ErrorLog(peticion.Localizador, Guid.Empty, evento, credencial.codigo, errorProceso);
                    return new CancelacionResponseDTO(Estado.ERROR, peticion.Source, peticion.Localizador, mensaje ?? errorProceso);
                }

                return new CancelacionResponseDTO(Estado.OK, peticion.Source, peticion.Localizador, mensaje);
            }
            catch (OperationCanceledException)
            {
                return new CancelacionResponseDTO(Estado.ERROR, peticion.Source, peticion.Localizador, "Error");
            }
            catch (Exception ex)
            {
                _logger.ErrorLog(peticion.Localizador, Guid.Empty, evento, credencial.codigo, ex.Message);
                return new CancelacionResponseDTO(Estado.ERROR, peticion.Source, peticion.Localizador, "Error");
            }
            finally
            {
                stopwatchTotal.Stop();
            }
        }

        // Devuelve el mensaje del proveedor y, si la cancelacion fue rechazada o no pudo interpretarse, el motivo del error.
        private static (string? mensaje, string? error) ProcesarRespuestaCancelacion(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return (null, "Respuesta vacia del proveedor.");

            var rs = Deserializar<CancelacionRs>(json);
            if (rs == null)
                return (null, "No fue posible interpretar la respuesta de la cancelacion de Foundtrip.");

            if (string.IsNullOrWhiteSpace(rs.Ok))
                return (null, "La respuesta de la cancelacion de Foundtrip no incluye el estatus (ok).");

            if (EsConfirmacion(rs.Ok))
                return (rs.Mensaje ?? "Reserva cancelada correctamente.", null);

            return (rs.Mensaje ?? "El proveedor rechazo la cancelacion.", $"Foundtrip rechazo la cancelacion: {rs.Mensaje ?? rs.Ok}");
        }

        private async Task<BusquedaRq?> ObjetoPeticionBusquedaAsync(Busqueda peticion, List<Trayecto> grupoTrayectos, IntegracionDTO credencial, CancellationToken TokenCancelacion)
        {
            var trayectoIda = grupoTrayectos.First();
            var trayectoVuelta = grupoTrayectos.Last();

            var tokenAgencia = credencial.Clave;
            if (string.IsNullOrWhiteSpace(tokenAgencia))
            {
                _logger.ErrorLog(peticion.Referencia, peticion.IdBusqueda, "Busqueda", credencial.codigo, "Foundtrip: no se encontro la credencial TokenAgencia.");
                return null;
            }

            var origen = await ObtenerUbicacionAsync(trayectoIda.Origen, peticion, credencial, TokenCancelacion).ConfigureAwait(false);
            var destino = await ObtenerUbicacionAsync(trayectoIda.Destino, peticion, credencial, TokenCancelacion).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(origen) || string.IsNullOrWhiteSpace(destino))
                return null;

            return new BusquedaRq
            {
                TokenAgencia = tokenAgencia,
                Nombre = ObtenerCredencial(credencial, "Nombre"),
                Apellido = ObtenerCredencial(credencial, "Apellido"),
                Email = ObtenerCredencial(credencial, "Email"),
                FechaDesde = trayectoIda.Fecha.ToString("yyyy-MM-dd"),
                FechaHasta = grupoTrayectos.Count > 1
                    ? trayectoVuelta.Fecha.ToString("yyyy-MM-dd")
                    : trayectoIda.Fecha.AddDays(1).ToString("yyyy-MM-dd"),
                Origen = origen,
                Destino = destino,
                HotelesMax = 5,
                Adulto = ContarPasajeros(peticion, TipoAdulto),
                Nino = ContarPasajeros(peticion, TipoNino),
                Infante = ContarPasajeros(peticion, TipoInfante)
            };
        }

        private async Task<string?> ObtenerUbicacionAsync(Ubicacion ubicacion, Busqueda peticion, IntegracionDTO credencial, CancellationToken TokenCancelacion)
        {
            if (ubicacion.EsIATA)
                return ubicacion.Codigo;

            // Camino rápido: usa datos pre-resueltos antes del bloque paralelo (evita acceso a BD en búsqueda).
            if (ubicacion.EsHotel && !string.IsNullOrWhiteSpace(ubicacion.Coordenadas)
                && ParsearCoordenadas(ubicacion.Coordenadas, out var latitudPre, out var longitudPre))
            {
                return string.Create(CultureInfo.InvariantCulture, $"{latitudPre},{longitudPre}");
            }

            if (!Guid.TryParse(ubicacion.Codigo, out var idHotel))
            {
                _logger.ErrorLog(peticion.Referencia, peticion.IdBusqueda, "Busqueda", credencial.codigo, $"Foundtrip: el codigo de hotel {ubicacion.Codigo} no es valido.");
                return null;
            }

            var hotel = await _context.Hoteles.AsNoTracking()
                .FirstOrDefaultAsync(h => h.IdHotel == idHotel, TokenCancelacion).ConfigureAwait(false);

            if (hotel == null)
            {
                _logger.ErrorLog(peticion.Referencia, peticion.IdBusqueda, "Busqueda", credencial.codigo, $"Foundtrip: no se encontro el hotel {ubicacion.Codigo}.");
                return null;
            }

            if (!ParsearCoordenadas(hotel.Coordenadas, out var latitud, out var longitud))
            {
                _logger.ErrorLog(peticion.Referencia, peticion.IdBusqueda, "Busqueda", credencial.codigo, $"Foundtrip: el hotel {hotel.Nombre} no tiene coordenadas validas.");
                return null;
            }

            return string.Create(CultureInfo.InvariantCulture, $"{latitud},{longitud}");
        }

        private static bool ParsearCoordenadas(string coordenadas, out double latitud, out double longitud)
        {
            latitud = 0;
            longitud = 0;

            if (string.IsNullOrWhiteSpace(coordenadas))
                return false;

            string? latitudCruda = null;
            string? longitudCruda = null;

            foreach (var token in coordenadas.Split(','))
            {
                var limpio = token.Trim();

                if (string.IsNullOrWhiteSpace(limpio))
                    continue;

                // Formato con prefijos: "lat:XX.XXX, lon:YY.YYY"
                if (limpio.StartsWith("lat:", StringComparison.OrdinalIgnoreCase))
                    latitudCruda = limpio[4..].Trim();
                else if (limpio.StartsWith("lon:", StringComparison.OrdinalIgnoreCase))
                    longitudCruda = limpio[4..].Trim();
                // Formato simple: "latitud, longitud" (primer valor = lat, segundo = lon)
                else if (latitudCruda == null)
                    latitudCruda = limpio;
                else if (longitudCruda == null)
                    longitudCruda = limpio;
            }

            return double.TryParse(latitudCruda, NumberStyles.Float, CultureInfo.InvariantCulture, out latitud)
                && double.TryParse(longitudCruda, NumberStyles.Float, CultureInfo.InvariantCulture, out longitud);
        }

        private static string ObtenerCredencial(IntegracionDTO credencial, string nombre)
        {
            return credencial.credencial.FirstOrDefault(c => c.nombre.Equals(nombre, StringComparison.CurrentCultureIgnoreCase))?.valor ?? string.Empty;
        }

        private static int ContarPasajeros(Busqueda peticion, string tipo)
        {
            return peticion.Pasajeros.Where(p => p.Tipo.Equals(tipo, StringComparison.OrdinalIgnoreCase)).Sum(p => p.Cantidad);
        }

        private async Task<ResponseTravelKitStatusDTO?> EjecutarPeticionAsync(
            Guid id, string referencia, string bodyJson, string url, string metodo,
            IntegracionDTO credencial, CancellationToken TokenCancelacion)
        {
            using var ctsTimeout = CancellationTokenSource.CreateLinkedTokenSource(TokenCancelacion);
            ctsTimeout.CancelAfter(TimeSpan.FromSeconds(TimeOutSegundos));

            var contenido = new StringContent(bodyJson, Encoding.UTF8, "application/json");

            return await _conexionesExternasRepositorio.PeticionExternaTravelKitAsync(
                id, referencia, credencial.codigo, contenido, CrearHeaders(), new List<string>(), url, metodo,
                ctsTimeout.Token, TimeOutSegundos, false).ConfigureAwait(false);
        }

        private static Dictionary<string, string> CrearHeaders() => new Dictionary<string, string>
        {
            { "Accept", "application/json" }
        };

        private async Task<List<DisponibilidadDTO>?> ProcesarRespuestaBusquedaAsync(string? json, Busqueda peticion, List<Trayecto> grupoTrayectos, IntegracionDTO credencial)
        {
            if (string.IsNullOrWhiteSpace(json))
                return null;

            var respuesta = Deserializar<BusquedaRs>(json);
            if (respuesta == null)
                return null;

            var opciones = (respuesta.Regulares ?? new List<OpcionTrasladoRs>())
                .Select(o => (Opcion: o, TipoTraslado: "COMPARTIDO"))
                .Concat((respuesta.Privados ?? new List<OpcionTrasladoRs>())
                    .Select(o => (Opcion: o, TipoTraslado: "PRIVADO")))
                .ToList();

            var trayectoIda = grupoTrayectos.First();
            var tipoItemEsperado = grupoTrayectos.Count > 1 ? 0 : ObtenerTipoItemEsperado(trayectoIda.Origen, trayectoIda.Destino);

            if (tipoItemEsperado.HasValue)
                opciones = opciones.Where(o => o.Opcion.TipoItem == tipoItemEsperado.Value).ToList();

            if (opciones.Count == 0)
            {
                _logger.FinPeticionGds(peticion.Referencia, peticion.IdBusqueda, "Busqueda", credencial.codigo, 0, "Foundtrip: la respuesta no contiene opciones de traslado para el sentido solicitado.");
                return new List<DisponibilidadDTO>();
            }

            var usuarioId = ExtraerUsuarioId(respuesta);

            return opciones.Select(o => MapearOpcion(o.Opcion, peticion, grupoTrayectos, credencial, usuarioId, o.TipoTraslado)).ToList();
        }

        private static string ExtraerUsuarioId(BusquedaRs respuesta)
        {
            var request = respuesta.Request;
            if (request == null)
                return string.Empty;

            try
            {
                var elemento = request.Value.ValueKind == JsonValueKind.Array ? request.Value[0] : request.Value;

                if (elemento.ValueKind == JsonValueKind.Object && elemento.TryGetProperty("usuario_id", out var usuarioId))
                {
                    return usuarioId.ValueKind switch
                    {
                        JsonValueKind.Number => usuarioId.GetRawText(),
                        JsonValueKind.String => usuarioId.GetString() ?? string.Empty,
                        _ => string.Empty
                    };
                }
            }
            catch (Exception)
            {
                // El eco del request no es crítico; se devuelve vacío.
            }

            return string.Empty;
        }

        private static int? ObtenerTipoItemEsperado(Ubicacion origen, Ubicacion destino)
        {
            if (origen.EsIATA && destino.EsHotel)
                return 1; // Entrada: aeropuerto -> hotel

            if (origen.EsHotel && destino.EsIATA)
                return 2; // Salida: hotel -> aeropuerto

            if (origen.EsHotel && destino.EsHotel)
                return 3; // Interhotel

            return null; // Aeropuerto -> aeropuerto: sin filtro
        }

        private DisponibilidadDTO MapearOpcion(OpcionTrasladoRs opcion, Busqueda peticion, List<Trayecto> grupoTrayectos, IntegracionDTO credencial, string usuarioId, string tipoTraslado)
        {
            var trayectoIda = grupoTrayectos.First();
            var trayectoVuelta = grupoTrayectos.Last();

            var complementos = opcion.ComplementosObligatorios ?? new List<ComplementoObligatorioRs>();
            var importeComplementos = complementos.Sum(c => (c.TotalIn ?? 0m) + (c.TotalOut ?? 0m));
            var importe = (opcion.Precio ?? 0m) + importeComplementos;
            var moneda = MapearMoneda(opcion.IdMoneda, peticion.Moneda);
            var pasajeros = peticion.Pasajeros.Sum(p => p.Cantidad);
            var horaInicio = trayectoIda.ObtenerHora().ToString(@"hh\:mm");
            var horaSalida = trayectoVuelta.ObtenerHora().ToString(@"hh\:mm");
            var idServicio = opcion.Id ?? Guid.NewGuid().ToString();
            var nombre = string.IsNullOrWhiteSpace(opcion.TituloOpcion) ? (opcion.TipoServicio ?? "Traslado") : opcion.TituloOpcion;
            var total = new TotalDTO(moneda, importe, 0m, importe);

            var tarifa = new TarifaDTO
            {
                Id = idServicio,
                IdPreReserva = Guid.NewGuid().ToString(),
                Category = CategoriaTraslado,
                Nombre = nombre,
                RangoEdad = string.Empty,
                CantidadAdultos = ContarPasajeros(peticion, TipoAdulto),
                CantidadNinos = ContarPasajeros(peticion, TipoNino),
                CantidadInfantes = ContarPasajeros(peticion, TipoInfante),
                DatosTarifa = new DatosTarifaDTO
                {
                    CodigoAuxiliar = idServicio,
                    TipoVehiculo = opcion.TipoServicio,
                    ImagenVehiculo = opcion.Img,
                    HoraInicio = horaInicio,
                    Extras = ExtraerComplementos(complementos, moneda)
                }
            };

            var auxiliares = new List<TpaDTO>
            {
                new TpaDTO("MonedaOrigen", moneda),
                new TpaDTO("IdMoneda", opcion.IdMoneda?.ToString(CultureInfo.InvariantCulture) ?? string.Empty),
                new TpaDTO("TipoTraslado", opcion.TipoTraslado?.ToString(CultureInfo.InvariantCulture) ?? string.Empty),
                new TpaDTO("TipoItem", opcion.TipoItem?.ToString(CultureInfo.InvariantCulture) ?? string.Empty),
                new TpaDTO("IdOrigen", opcion.IdOrigen?.ToString(CultureInfo.InvariantCulture) ?? string.Empty),
                new TpaDTO("IdDestino", opcion.IdDestino?.ToString(CultureInfo.InvariantCulture) ?? string.Empty),
                new TpaDTO("UsuarioId", usuarioId ?? string.Empty)
            };

            return new DisponibilidadDTO
            {
                Source = credencial.CodigoIntegrador,
                SourceName = credencial.nombre,
                Id = Guid.NewGuid().ToString(),
                Auxiliares = auxiliares,
                Plan = nombre,
                Duracion = string.Empty,
                Tipo = tipoTraslado,
                FechaInicio = trayectoIda.FechaHora,
                FechaSalida = trayectoVuelta.FechaHora,
                Grupo = grupoTrayectos[0].Grupo,
                HoraInicio = horaInicio,
                HoraSalida = horaSalida,
                Imagen = opcion.Img ?? string.Empty,
                Precio = new PrecioDTO(total, new List<PTCTotalDTO> { new PTCTotalDTO(TipoAdulto, pasajeros, total) }),
                Tarifas = new List<TarifaDTO> { tarifa }
            };
        }

        private static List<DatosExtraDTO>? ExtraerComplementos(List<ComplementoObligatorioRs> complementos, string moneda)
        {
            if (complementos.Count == 0)
                return null;

            return complementos
                .Where(c => !string.IsNullOrWhiteSpace(c.Nombre))
                .Select(c => new DatosExtraDTO
                {
                    Id = c.Nombre,
                    Descripcion = c.Nombre,
                    Importe = (c.TotalIn ?? 0m) + (c.TotalOut ?? 0m),
                    Moneda = moneda,
                    Obligatorio = true,
                    PorPersona = false
                })
                .ToList();
        }

        private static string MapearMoneda(int? idMoneda, string monedaPeticion)
        {
            return idMoneda == 1 ? MonedaDolar : monedaPeticion;
        }

        private ValidacionPreReservaRq? ObjetoPeticionValidacion(Busqueda peticion, IntegracionDTO credencial, DisponibilidadDTO disponibilidadSeleccionada)
        {
            var trayectosOrdenados = peticion.Trayectos.OrderBy(t => t.Numero).ToList();
            var trayectoIda = trayectosOrdenados.First();
            var trayectoVuelta = trayectosOrdenados.Last();

            var tokenAgencia = credencial.Clave;
            if (string.IsNullOrWhiteSpace(tokenAgencia))
            {
                _logger.ErrorLog(peticion.Referencia, peticion.IdBusqueda, "PreReserva", credencial.codigo, "Foundtrip: no se encontro la credencial TokenAgencia.");
                return null;
            }

            var idOrigen = ParsearAuxiliarEntero(disponibilidadSeleccionada, "IdOrigen");
            var idDestino = ParsearAuxiliarEntero(disponibilidadSeleccionada, "IdDestino");

            if (!idOrigen.HasValue || !idDestino.HasValue)
            {
                _logger.ErrorLog(peticion.Referencia, peticion.IdBusqueda, "PreReserva", credencial.codigo, "Foundtrip: la tarifa seleccionada no tiene los ids de origen/destino del proveedor.");
                return null;
            }

            var tipoTrasladoRaw = ParsearAuxiliarEntero(disponibilidadSeleccionada, "TipoTraslado");
            var tipoItem = ParsearAuxiliarEntero(disponibilidadSeleccionada, "TipoItem");
            var tarifaSeleccionada = disponibilidadSeleccionada.Tarifas.FirstOrDefault();

            return new ValidacionPreReservaRq
            {
                TokenAgencia = tokenAgencia,
                Nombre = ObtenerCredencial(credencial, "Nombre"),
                Apellido = ObtenerCredencial(credencial, "Apellido"),
                Email = ObtenerCredencial(credencial, "Email"),
                Request = new RequestValidacionRq
                {
                    UsuarioId = ObtenerAuxiliar(disponibilidadSeleccionada, "UsuarioId"),
                    FechaDesde = trayectoIda.Fecha.ToString("yyyy-MM-dd"),
                    FechaHasta = trayectosOrdenados.Count > 1
                        ? trayectoVuelta.Fecha.ToString("yyyy-MM-dd")
                        : trayectoIda.Fecha.AddDays(1).ToString("yyyy-MM-dd"),
                    Origen = idOrigen?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                    Destino = idDestino?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                    Adulto = ContarPasajeros(peticion, TipoAdulto),
                    Nino = ContarPasajeros(peticion, TipoNino),
                    Infante = ContarPasajeros(peticion, TipoInfante)
                },
                IdOrigen = idOrigen,
                IdDestino = idDestino,
                // El doc espera 1: One Way / 0: Roundtrip; el proveedor manda 1/2/3 para one-way y 0 para roundtrip.
                TipoTraslado = tipoTrasladoRaw.HasValue ? (tipoTrasladoRaw.Value == 0 ? 0 : 1) : (int?)null,
                TipoItem = tipoItem,
                TipoServicio = tarifaSeleccionada?.DatosTarifa?.TipoVehiculo
            };
        }

        private DisponibilidadDTO? ProcesarRespuestaValidacion(string? json, DisponibilidadDTO disponibilidadSeleccionada, TarifaDTO tarifaSeleccionada, Busqueda peticion, IntegracionDTO credencial)
        {
            var respuesta = Deserializar<ValidacionPreReservaRs>(json);
            if (respuesta == null || !respuesta.Precio.HasValue)
                return null;

            if (!string.IsNullOrWhiteSpace(respuesta.Nota))
            {
                _logger.FinPeticionGds(peticion.Referencia, peticion.IdBusqueda, "PreReserva", credencial.codigo, 0, $"Foundtrip validacion: {respuesta.Nota}");
            }

            var precioBase = respuesta.Precio.Value;
            var moneda = ObtenerAuxiliar(disponibilidadSeleccionada, "MonedaOrigen");
            if (string.IsNullOrWhiteSpace(moneda))
                moneda = MonedaDolar;

            var importeComplementos = (tarifaSeleccionada.DatosTarifa?.Extras ?? new List<DatosExtraDTO>())
                .Where(e => e.Obligatorio)
                .Sum(e => e.Importe ?? 0m);
            var importe = precioBase + importeComplementos;
            var pasajeros = peticion.Pasajeros.Sum(p => p.Cantidad);
            var total = new TotalDTO(moneda, importe, 0m, importe);

            return new DisponibilidadDTO
            {
                Source = disponibilidadSeleccionada.Source,
                SourceName = disponibilidadSeleccionada.SourceName,
                Id = disponibilidadSeleccionada.Id,
                Auxiliares = disponibilidadSeleccionada.Auxiliares,
                Plan = disponibilidadSeleccionada.Plan,
                Duracion = disponibilidadSeleccionada.Duracion,
                Tipo = disponibilidadSeleccionada.Tipo,
                FechaInicio = disponibilidadSeleccionada.FechaInicio,
                FechaSalida = disponibilidadSeleccionada.FechaSalida,
                HoraInicio = disponibilidadSeleccionada.HoraInicio,
                HoraSalida = disponibilidadSeleccionada.HoraSalida,
                Imagen = disponibilidadSeleccionada.Imagen,
                Precio = new PrecioDTO(total, new List<PTCTotalDTO> { new PTCTotalDTO(TipoAdulto, pasajeros, total) }),
                Tarifas = disponibilidadSeleccionada.Tarifas
            };
        }

        private ReservaRq? ObjetoPeticionReserva(ReservaDTO peticion, Busqueda busqueda, IntegracionDTO credencial, DisponibilidadDTO disponibilidadSeleccionada, TarifaDTO tarifaSeleccionada)
        {
            var trayectosOrdenados = busqueda.Trayectos.OrderBy(t => t.Numero).ToList();
            var trayectoIda = trayectosOrdenados.First();
            var trayectoVuelta = trayectosOrdenados.Last();

            var tokenAgencia = credencial.Clave;
            if (string.IsNullOrWhiteSpace(tokenAgencia))
            {
                _logger.ErrorLog(busqueda.Referencia, busqueda.IdBusqueda, "Reserva", credencial.codigo, "Foundtrip: no se encontro la credencial TokenAgencia.");
                return null;
            }

            var idOrigen = ObtenerAuxiliar(disponibilidadSeleccionada, "IdOrigen");
            var idDestino = ObtenerAuxiliar(disponibilidadSeleccionada, "IdDestino");

            if (string.IsNullOrWhiteSpace(idOrigen) || string.IsNullOrWhiteSpace(idDestino))
            {
                _logger.ErrorLog(busqueda.Referencia, busqueda.IdBusqueda, "Reserva", credencial.codigo, "Foundtrip: la tarifa seleccionada no tiene los ids de origen/destino del proveedor.");
                return null;
            }

            var precioValidado = disponibilidadSeleccionada.Precio?.Total?.Valor ?? 0m;
            if (precioValidado <= 0m)
            {
                _logger.ErrorLog(busqueda.Referencia, busqueda.IdBusqueda, "Reserva", credencial.codigo, "Foundtrip: la tarifa seleccionada no tiene un precio validado para la reserva.");
                return null;
            }

            var titular = peticion.Pasajeros?.FirstOrDefault();
            var tipoTrasladoRaw = ParsearAuxiliarEntero(disponibilidadSeleccionada, "TipoTraslado");
            var esRoundtrip = trayectosOrdenados.Count > 1;

            return new ReservaRq
            {
                TokenAgencia = tokenAgencia,
                Email = ObtenerCredencial(credencial, "Email"),
                ReferenciaAgencia = busqueda.Referencia,
                NombreTitular = titular?.Nombres ?? string.Empty,
                ApellidoTitular = titular?.Apellidos ?? string.Empty,
                TelefonoTitular = string.IsNullOrWhiteSpace(peticion.Telefono) ? null : peticion.Telefono,
                EmailTitular = string.IsNullOrWhiteSpace(peticion.Email) ? null : peticion.Email,
                NroPasaporte = string.IsNullOrWhiteSpace(titular?.Documento) ? null : titular.Documento,
                Traslados = new List<TrasladoReservaRq>
                {
                    new TrasladoReservaRq
                    {
                        Id = tarifaSeleccionada.Id,
                        // El doc espera 1: One Way / 0: Roundtrip; el proveedor manda 1/2/3 para one-way y 0 para roundtrip.
                        TipoTraslado = tipoTrasladoRaw.HasValue ? (tipoTrasladoRaw.Value == 0 ? 0 : 1) : 0,
                        TipoItem = ParsearAuxiliarEntero(disponibilidadSeleccionada, "TipoItem"),
                        IdOrigen = idOrigen,
                        IdDestino = idDestino,
                        TipoServicio = tarifaSeleccionada.DatosTarifa?.TipoVehiculo,
                        TituloOpcion = tarifaSeleccionada.Nombre ?? string.Empty,
                        Precio = precioValidado,
                        IdMoneda = ObtenerAuxiliar(disponibilidadSeleccionada, "IdMoneda"),
                        Observacion = string.IsNullOrWhiteSpace(peticion.Observaciones) ? null : peticion.Observaciones
                    }
                },
                Request = new RequestReservaRq
                {
                    UsuarioId = ObtenerAuxiliar(disponibilidadSeleccionada, "UsuarioId"),
                    FechaDesde = trayectoIda.Fecha.ToString("yyyy-MM-dd"),
                    FechaHasta = trayectosOrdenados.Count > 1
                        ? trayectoVuelta.Fecha.ToString("yyyy-MM-dd")
                        : trayectoIda.Fecha.AddDays(1).ToString("yyyy-MM-dd"),
                    Adulto = ContarPasajeros(busqueda, TipoAdulto),
                    Nino = ContarPasajeros(busqueda, TipoNino),
                    Infante = ContarPasajeros(busqueda, TipoInfante)
                },
                HoraIda = FormatearHora(trayectoIda.Hora),
                HoraVuelta = esRoundtrip ? FormatearHora(trayectoVuelta.Hora) : string.Empty
            };
        }

        // Documentacion de respuesta de reserva pendiente: se extrae el localizador de forma
        // defensiva de los campos mas comunes y el precio se toma del validado en la pre-reserva.
        private (string? localizador, PrecioReservaDTO? precio, string? error) ProcesarRespuestaReserva(string? json, DisponibilidadDTO disponibilidadSeleccionada, IntegracionDTO credencial)
        {
            if (string.IsNullOrWhiteSpace(json))
                return (null, null, "Respuesta vacia del proveedor.");

            ReservaRs? rs = null;
            try
            {
                rs = JsonSerializer.Deserialize<ReservaRs>(json, OpcionesJson);
            }
            catch (JsonException)
            {
                // JSON inesperado: se intenta la extraccion defensiva mas abajo.
            }

            if (rs != null && !string.IsNullOrWhiteSpace(rs.Ok) && !EsConfirmacion(rs.Ok))
                return (null, null, $"Foundtrip rechazo la reserva: {rs.Mensaje ?? rs.Ok}");

            var localizador = rs?.Referencia ?? rs?.IdReserva;
            if (string.IsNullOrWhiteSpace(localizador))
                localizador = ExtraerLocalizadorReserva(json);

            if (string.IsNullOrWhiteSpace(localizador))
                return (null, null, "No se encontro localizador en la respuesta de reserva de Foundtrip.");

            var moneda = ObtenerAuxiliar(disponibilidadSeleccionada, "MonedaOrigen");
            if (string.IsNullOrWhiteSpace(moneda))
                moneda = MonedaDolar;

            var importe = disponibilidadSeleccionada.Precio?.Total?.Valor ?? 0m;
            var total = new TotalReservaDTO(moneda, importe, 0m, importe);
            var precio = new PrecioReservaDTO(credencial.CodigoIntegrador, total, new List<PTCTotalResevaDTO> { new PTCTotalResevaDTO(TipoAdulto, 1, total) });

            return (localizador, precio, null);
        }

        private static bool EsConfirmacion(string ok)
        {
            var valor = ok.Trim();
            return valor.Equals("true", StringComparison.OrdinalIgnoreCase) || valor == "1";
        }

        private static string? ExtraerLocalizadorReserva(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return null;

            try
            {
                using var documento = JsonDocument.Parse(json);
                var nombres = new[] { "localizador", "referencia", "numero_reserva", "codigo_reserva", "id_reserva", "reserva", "id" };
                return BuscarLocalizador(documento.RootElement, nombres, 0);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static string? BuscarLocalizador(JsonElement elemento, string[] nombres, int profundidad)
        {
            if (elemento.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in elemento.EnumerateArray())
                {
                    var localizador = BuscarLocalizador(item, nombres, profundidad + 1);
                    if (!string.IsNullOrWhiteSpace(localizador))
                        return localizador;
                }
                return null;
            }

            if (elemento.ValueKind != JsonValueKind.Object || profundidad > 3)
                return null;

            foreach (var propiedad in elemento.EnumerateObject())
            {
                if (propiedad.Value.ValueKind == JsonValueKind.String &&
                    nombres.Any(n => NormalizarNombre(n).Equals(NormalizarNombre(propiedad.Name), StringComparison.OrdinalIgnoreCase)))
                {
                    var valor = propiedad.Value.GetString();
                    if (!string.IsNullOrWhiteSpace(valor))
                        return valor;
                }
            }

            foreach (var propiedad in elemento.EnumerateObject())
            {
                if (propiedad.Value.ValueKind == JsonValueKind.Object)
                {
                    var localizador = BuscarLocalizador(propiedad.Value, nombres, profundidad + 1);
                    if (!string.IsNullOrWhiteSpace(localizador))
                        return localizador;
                }
            }

            return null;
        }

        private static string NormalizarNombre(string nombre)
        {
            return new string(nombre.Where(char.IsLetterOrDigit).ToArray());
        }

        private static string FormatearHora(string? hora)
        {
            return TimeSpan.TryParse(hora, CultureInfo.InvariantCulture, out var tiempo) ? tiempo.ToString(@"hh\:mm") : string.Empty;
        }

        private static string ObtenerAuxiliar(DisponibilidadDTO disponibilidad, string codigo)
        {
            return disponibilidad.Auxiliares?
                .FirstOrDefault(a => a.Code.Equals(codigo, StringComparison.OrdinalIgnoreCase))?.Valor?.ToString() ?? string.Empty;
        }

        private static int? ParsearAuxiliarEntero(DisponibilidadDTO disponibilidad, string codigo)
        {
            var valor = ObtenerAuxiliar(disponibilidad, codigo);
            return int.TryParse(valor, NumberStyles.Integer, CultureInfo.InvariantCulture, out var entero) ? entero : (int?)null;
        }

        private static T? Deserializar<T>(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return default;

            try
            {
                return JsonSerializer.Deserialize<T>(json, OpcionesJson);
            }
            catch (JsonException)
            {
                return default;
            }
        }

        private static string? ValorONull(string? valor)
        {
            return string.IsNullOrWhiteSpace(valor) ? null : valor;
        }

        private static string Truncar(string? texto)
        {
            if (string.IsNullOrEmpty(texto))
                return string.Empty;

            return texto.Length <= LongitudMaximaLog ? texto : texto.Substring(0, LongitudMaximaLog);
        }
    }
}
