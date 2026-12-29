using Microsoft.EntityFrameworkCore;
using Naideth.Central.Dominio.Hoteles;
using Naideth.Traslados.Aplicacion.AppLoggers.Interfaces;
using Naideth.Traslados.Aplicacion.Busquedas.DTO.Rq;
using Naideth.Traslados.Aplicacion.Busquedas.DTO.Rs;
using Naideth.Traslados.Aplicacion.Componentes.Hotelbeds.Interfaces;
using Naideth.Traslados.Aplicacion.Comunes.DTO.Rq;
using Naideth.Traslados.Aplicacion.Cancelaciones.DTO;
using Naideth.Traslados.Aplicacion.Cancelaciones.DTO.Rs;
using Naideth.Traslados.Aplicacion.Comunes.DTO.Rs;
using Naideth.Traslados.Aplicacion.ConexionesExternas.DTO;
using Naideth.Traslados.Aplicacion.ConexionesExternas.Interfaces;
using Naideth.Traslados.Aplicacion.Reservas.DTO.Rq;
using Naideth.Traslados.Aplicacion.Reservas.DTO.Rs;
using Naideth.Traslados.Dominio.Busquedas;
using Naideth.Traslados.Dominio.Estados;
using Naideth.Traslados.Dominio.Trayectos;
using Naideth.Traslados.Infrastructura.AccesoDatos.interfaces;
using Naideth.Traslados.Infrastructura.Hotelbeds.Models.Rq;
using Naideth.Traslados.Infrastructura.Hotelbeds.Models.Rs;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Naideth.Traslados.Infrastructura.Hotelbeds
{
    internal class HotelbedsRepositorio : IHotelbedsRepositorio
    {
        private readonly IApplicationDbContext _context;
        private readonly IConexionesExternasRepositorio _conexionesExternasRepositorio;
        private readonly IAppLoggerServicio _logger;

        private const string TipoAdulto = "ADT";
        private const string TipoNino = "CHD";
        private const string TipoInfante = "INF";
        private const string CategoriaTraslado = "Traslado";
        private const string RutaBase = "/transfer-api/1.0/availability";
        private const string RutaBookings = "/transfer-api/1.0/bookings";
        private const string IdiomaPorDefecto = "en";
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

        public HotelbedsRepositorio(IApplicationDbContext context, IConexionesExternasRepositorio conexionesExternasRepositorio, IAppLoggerServicio logger)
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
                    _logger.ErrorLog(peticion.Referencia, idBusqueda, evento, credencial.codigo, "Hotelbeds requiere al menos un trayecto para la busqueda.");
                    return new ResponseDTO(Estado.ERROR, null);
                }

                var apiKey = credencial.Clave;
                var secret = ObtenerCredencial(credencial, "Secret");

                if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(secret))
                {
                    _logger.ErrorLog(peticion.Referencia, idBusqueda, evento, credencial.codigo, "Hotelbeds: no se encontraron las credenciales ApiKey/Secret.");
                    return new ResponseDTO(Estado.ERROR, null);
                }

                // Cada grupo de trayectos se procesa como una busqueda independiente
                // (una URL por grupo); las disponibilidades se consolidan al final.
                var todasLasDisponibilidades = new List<DisponibilidadDTO>();
                var algunGrupoProcesado = false;

                foreach (var grupoTrayectos in peticion.ObtenerGrupos())
                {
                    var numeroGrupo = grupoTrayectos[0].Grupo;

                    try
                    {
                        var url = await ConstruirUrlBusquedaAsync(peticion, grupoTrayectos, credencial, TokenCancelacion).ConfigureAwait(false);
                        if (url == null)
                        {
                            _logger.ErrorLog(peticion.Referencia, idBusqueda, evento, credencial.codigo, $"Hotelbeds: no fue posible construir la URL de busqueda del grupo {numeroGrupo}.");
                            continue;
                        }

                        _logger.FinPeticionGds(peticion.Referencia, idBusqueda, evento, credencial.codigo, 0, $"Inicio Peticion Hotelbeds BUSQUEDA (grupo {numeroGrupo}) = {url}");

                        var respuesta = await EjecutarPeticionAsync(idBusqueda, peticion.Referencia, url, credencial, TokenCancelacion).ConfigureAwait(false);

                        if (respuesta == null || respuesta.Status == false || respuesta.Ex != null)
                        {
                            var error = respuesta?.Ex?.Message ?? "Sin respuesta del proveedor";
                            _logger.ErrorLog(peticion.Referencia, idBusqueda, evento, credencial.codigo, $"Hotelbeds grupo {numeroGrupo}: {error}");
                            continue;
                        }

                        if (!EsExitoso(respuesta.StatusCode))
                        {
                            _logger.ErrorLog(peticion.Referencia, idBusqueda, evento, credencial.codigo, $"Hotelbeds grupo {numeroGrupo} respondio con HTTP {(int)respuesta.StatusCode}.");
                            continue;
                        }

                        _logger.FinPeticionGds(peticion.Referencia, idBusqueda, evento, credencial.codigo, stopwatchTotal.Elapsed.TotalSeconds, $"Fin Peticion Hotelbeds BUSQUEDA (grupo {numeroGrupo}) = {Truncar(respuesta.Data?.ToString())}");

                        var disponibilidades = ProcesarRespuestaBusquedaAsync(respuesta.Data?.ToString(), peticion, grupoTrayectos, credencial);
                        if (disponibilidades == null)
                        {
                            _logger.ErrorLog(peticion.Referencia, idBusqueda, evento, credencial.codigo, $"Hotelbeds grupo {numeroGrupo}: no fue posible interpretar la respuesta.");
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
                        _logger.ErrorLog(peticion.Referencia, idBusqueda, evento, credencial.codigo, $"Hotelbeds grupo {numeroGrupo}: {ex.Message}");
                    }
                }

                if (!algunGrupoProcesado)
                {
                    _logger.ErrorLog(peticion.Referencia, idBusqueda, evento, credencial.codigo, "Hotelbeds: ninguno de los grupos de la busqueda pudo procesarse.");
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

        public async Task<ReservaResponseDTO> ReservaAsync(ReservaDTO peticion, Busqueda busqueda, IntegracionDTO credencial, DisponibilidadDTO disponibilidadSeleccionada, CancellationToken TokenCancelacion)
        {
            const string evento = "Reserva";
            var idPreReserva = peticion.IdPreReserva;

            if (credencial == null)
                return new ReservaResponseDTO(Estado.ERROR, string.Empty, null);

            var tarifaSeleccionada = disponibilidadSeleccionada?.Tarifas?.FirstOrDefault();
            if (tarifaSeleccionada == null)
            {
                _logger.ErrorLog(busqueda.Referencia, idPreReserva, evento, credencial.codigo, "Hotelbeds requiere una tarifa seleccionada para la reserva.");
                return new ReservaResponseDTO(Estado.ERROR, string.Empty, null);
            }

            var stopwatchTotal = Stopwatch.StartNew();

            try
            {
                var rq = ObjetoPeticionReserva(peticion, busqueda, credencial, disponibilidadSeleccionada, tarifaSeleccionada);
                if (rq == null)
                    return new ReservaResponseDTO(Estado.ERROR, string.Empty, null);

                var dataJson = JsonSerializer.Serialize(rq, OpcionesJsonPeticion);
                var url = $"{credencial.EndPoint.TrimEnd('/')}{RutaBookings}";

                _logger.FinPeticionGds(busqueda.Referencia, idPreReserva, evento, credencial.codigo, 0, $"Inicio Peticion Hotelbeds RESERVA = {dataJson}");

                var respuesta = await EjecutarPeticionAsync(idPreReserva, busqueda.Referencia, dataJson, url, "POST", credencial, TokenCancelacion).ConfigureAwait(false);

                if (respuesta == null || respuesta.Status == false || respuesta.Ex != null)
                {
                    var error = respuesta?.Ex?.Message ?? "Sin respuesta del proveedor";
                    _logger.ErrorLog(busqueda.Referencia, idPreReserva, evento, credencial.codigo, error);
                    return new ReservaResponseDTO(Estado.ERROR, string.Empty, null);
                }

                if (!EsExitoso(respuesta.StatusCode))
                {
                    _logger.ErrorLog(busqueda.Referencia, idPreReserva, evento, credencial.codigo, $"Hotelbeds respondio con HTTP {(int)respuesta.StatusCode}.");
                    return new ReservaResponseDTO(Estado.ERROR, string.Empty, null);
                }

                _logger.FinPeticionGds(busqueda.Referencia, idPreReserva, evento, credencial.codigo, stopwatchTotal.Elapsed.TotalSeconds, $"Fin Peticion Hotelbeds RESERVA = {Truncar(respuesta.Data?.ToString())}");

                string? jsonRespuesta = respuesta.Data?.ToString();
                var (localizador, precioReserva, errorReserva) = ProcesarRespuestaReserva(jsonRespuesta, disponibilidadSeleccionada, credencial);
                if (string.IsNullOrEmpty(localizador))
                {
                    _logger.ErrorLog(busqueda.Referencia, idPreReserva, evento, credencial.codigo, errorReserva ?? "No fue posible determinar la referencia de la reserva de Hotelbeds.");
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
                _logger.ErrorLog(peticion.Localizador, Guid.Empty, evento, credencial.codigo, "Hotelbeds: no se recibio localizador (reference) para cancelar.");
                return new CancelacionResponseDTO(Estado.ERROR, peticion.Source, peticion.Localizador, "Localizador no disponible");
            }

            var stopwatchTotal = Stopwatch.StartNew();

            try
            {
                var idioma = ObtenerIdioma(credencial);
                var url = $"{credencial.EndPoint.TrimEnd('/')}{RutaBookings}/{idioma}/reference/{peticion.Localizador}";

                _logger.FinPeticionGds(peticion.Localizador, Guid.Empty, evento, credencial.codigo, 0, $"Inicio Peticion Hotelbeds CANCELACION = {url}");

                var respuesta = await EjecutarPeticionAsync(Guid.Empty, peticion.Localizador, url, "DELETE", credencial, TokenCancelacion).ConfigureAwait(false);

                if (respuesta == null || respuesta.Status == false || respuesta.Ex != null)
                {
                    var error = respuesta?.Ex?.Message ?? "Sin respuesta del proveedor";
                    _logger.ErrorLog(peticion.Localizador, Guid.Empty, evento, credencial.codigo, error);
                    return new CancelacionResponseDTO(Estado.ERROR, peticion.Source, peticion.Localizador, "Error");
                }

                _logger.FinPeticionGds(peticion.Localizador, Guid.Empty, evento, credencial.codigo, stopwatchTotal.Elapsed.TotalSeconds, $"Fin Peticion Hotelbeds CANCELACION = {Truncar(respuesta.Data?.ToString())}");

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

        // La cancelacion devuelve la misma estructura que el detalle del booking con el estado cambiado.
        private static (string? mensaje, string? error) ProcesarRespuestaCancelacion(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return (null, "Respuesta vacia del proveedor.");

            var rs = Deserializar<HotelbedsReservaRs>(json);
            var booking = rs?.Bookings?.FirstOrDefault();
            if (booking == null)
                return (null, "No fue posible interpretar la respuesta de la cancelacion de Hotelbeds.");

            if (string.IsNullOrWhiteSpace(booking.Status))
                return (null, "La respuesta de la cancelacion de Hotelbeds no incluye el estado del booking.");

            if (EsCancelado(booking.Status))
            {
                var cargos = booking.TotalAmount.GetValueOrDefault() != 0
                    ? $" Cargos de cancelacion: {booking.TotalAmount.Value.ToString("0.##", CultureInfo.InvariantCulture)} {booking.Currency ?? string.Empty}".Trim()
                    : string.Empty;
                return ($"Reserva cancelada correctamente.{cargos}", null);
            }

            return ($"El proveedor mantiene el booking en estado {booking.Status}.", $"Hotelbeds rechazo la cancelacion: booking en estado {booking.Status}.");
        }

        private static bool EsCancelado(string? estado)
        {
            return string.Equals(estado, "CANCELLED", StringComparison.OrdinalIgnoreCase);
        }

        private HotelbedsReservaRq? ObjetoPeticionReserva(ReservaDTO peticion, Busqueda busqueda, IntegracionDTO credencial, DisponibilidadDTO disponibilidadSeleccionada, TarifaDTO tarifaSeleccionada)
        {
            var rateKey = ObtenerAuxiliar(disponibilidadSeleccionada, "RateKey");
            if (string.IsNullOrWhiteSpace(rateKey))
                rateKey = tarifaSeleccionada.DatosTarifa?.CodigoAuxiliar ?? string.Empty;

            if (string.IsNullOrWhiteSpace(rateKey))
            {
                _logger.ErrorLog(busqueda.Referencia, busqueda.IdBusqueda, "Reserva", credencial.codigo, "Hotelbeds: la tarifa seleccionada no tiene rateKey para confirmar.");
                return null;
            }

            _logger.ConfirmacionLog(busqueda.Referencia, busqueda.IdBusqueda, "Reserva", credencial.codigo,
                "Hotelbeds: reserva sin datos de vuelo (transferDetails omitido por decision).");

            var titular = peticion.Pasajeros?.FirstOrDefault();

            return new HotelbedsReservaRq
            {
                Language = ObtenerIdioma(credencial),
                Holder = new HotelbedsHolderRq
                {
                    Name = titular?.Nombres ?? string.Empty,
                    Surname = titular?.Apellidos ?? string.Empty,
                    Email = peticion.Email ?? string.Empty,
                    Phone = peticion.Telefono ?? string.Empty
                },
                Transfers = new List<HotelbedsTransferRq> { new HotelbedsTransferRq { RateKey = rateKey } },
                ClientReference = string.IsNullOrWhiteSpace(busqueda.Referencia) ? null : busqueda.Referencia,
                Remark = string.IsNullOrWhiteSpace(peticion.Observaciones) ? null : peticion.Observaciones
            };
        }

        // Procesa la respuesta oficial del booking: reference, status CONFIRMED y precio confirmado
        // (fallback a la disponibilidad cacheada si el proveedor no devuelve price).
        private (string? localizador, PrecioReservaDTO? precio, string? error) ProcesarRespuestaReserva(string? json, DisponibilidadDTO disponibilidadSeleccionada, IntegracionDTO credencial)
        {
            if (string.IsNullOrWhiteSpace(json))
                return (null, null, "Respuesta vacia del proveedor.");

            var localizador = BuscarLocalizador(json);

            if (string.IsNullOrWhiteSpace(localizador))
                return (null, null, "No se encontro la referencia de la reserva en la respuesta de Hotelbeds.");

            string moneda;
            decimal importe;
            int cantidadPax = 1;

            try
            {
                var reservaRs = JsonSerializer.Deserialize<HotelbedsReservaRs>(json, OpcionesJson);
                var booking = reservaRs?.Bookings?.FirstOrDefault();
                var transfer = booking?.Transfers?.FirstOrDefault();

                if (booking != null && !string.IsNullOrWhiteSpace(booking.Status) &&
                    !booking.Status.Equals("CONFIRMED", StringComparison.OrdinalIgnoreCase))
                    return (null, null, $"La reserva de Hotelbeds quedo en estado {booking.Status}.");

                if (transfer?.Price?.TotalAmount != null)
                {
                    importe = transfer.Price.TotalAmount.Value;
                    moneda = string.IsNullOrWhiteSpace(transfer.Price.CurrencyId)
                        ? ObtenerMonedaCache(disponibilidadSeleccionada)
                        : transfer.Price.CurrencyId;
                }
                else
                {
                    moneda = ObtenerMonedaCache(disponibilidadSeleccionada);
                    importe = disponibilidadSeleccionada.Precio?.Total?.Valor ?? 0m;
                }

                cantidadPax = transfer?.Paxes?.Count ?? 1;
                if (cantidadPax < 1)
                    cantidadPax = 1;
            }
            catch (JsonException)
            {
                moneda = ObtenerMonedaCache(disponibilidadSeleccionada);
                importe = disponibilidadSeleccionada.Precio?.Total?.Valor ?? 0m;
            }

            var total = new TotalReservaDTO(moneda, importe, 0m, importe);
            var precio = new PrecioReservaDTO(credencial.CodigoIntegrador, total, new List<PTCTotalResevaDTO> { new PTCTotalResevaDTO(TipoAdulto, cantidadPax, total) });

            return (localizador, precio, null);
        }

        private static string ObtenerMonedaCache(DisponibilidadDTO disponibilidadSeleccionada)
        {
            var moneda = ObtenerAuxiliar(disponibilidadSeleccionada, "MonedaOrigen");
            return string.IsNullOrWhiteSpace(moneda) ? "USD" : moneda;
        }

        private static string? BuscarLocalizador(string json)
        {
            try
            {
                using var documento = JsonDocument.Parse(json);
                return BuscarPropiedad(documento.RootElement, "reference", 0);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static string? BuscarPropiedad(JsonElement elemento, string nombre, int profundidad)
        {
            if (profundidad > 10)
                return null;

            if (elemento.ValueKind == JsonValueKind.Object)
            {
                foreach (var propiedad in elemento.EnumerateObject())
                {
                    if (propiedad.Name.Equals(nombre, StringComparison.OrdinalIgnoreCase) && propiedad.Value.ValueKind == JsonValueKind.String)
                        return propiedad.Value.GetString();

                    var resultado = BuscarPropiedad(propiedad.Value, nombre, profundidad + 1);
                    if (resultado != null)
                        return resultado;
                }
            }
            else if (elemento.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in elemento.EnumerateArray())
                {
                    var resultado = BuscarPropiedad(item, nombre, profundidad + 1);
                    if (resultado != null)
                        return resultado;
                }
            }

            return null;
        }

        private static string ObtenerAuxiliar(DisponibilidadDTO disponibilidad, string codigo)
        {
            return disponibilidad.Auxiliares?
                .FirstOrDefault(a => a.Code.Equals(codigo, StringComparison.OrdinalIgnoreCase))?.Valor?.ToString() ?? string.Empty;
        }

        private async Task<string?> ConstruirUrlBusquedaAsync(Busqueda peticion, List<Trayecto> grupoTrayectos, IntegracionDTO credencial, CancellationToken tokenCancelacion)
        {
            var trayectoIda = grupoTrayectos.First();
            var trayectoVuelta = grupoTrayectos.Last();

            var origen = await ObtenerUbicacionAsync(trayectoIda.Origen, peticion, credencial, "origen", tokenCancelacion).ConfigureAwait(false);
            var destino = await ObtenerUbicacionAsync(trayectoIda.Destino, peticion, credencial, "destino", tokenCancelacion).ConfigureAwait(false);

            if (origen == null || destino == null)
                return null;

            var outbound = trayectoIda.FechaHora.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
            var adulto = ContarPasajeros(peticion, TipoAdulto);
            var nino = ContarPasajeros(peticion, TipoNino);
            var infante = ContarPasajeros(peticion, TipoInfante);

            var url = $"{credencial.EndPoint.TrimEnd('/')}{RutaBase}/{ObtenerIdioma(credencial)}/from/{origen.Value.Tipo}/{FormatearCodigoUbicacion(origen.Value)}/to/{destino.Value.Tipo}/{FormatearCodigoUbicacion(destino.Value)}/{outbound}";

            if (grupoTrayectos.Count > 1)
                url += $"/{trayectoVuelta.FechaHora.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)}";

            url += $"/{adulto}/{nino}/{infante}";

            return url;
        }

        private static string FormatearCodigoUbicacion((string Tipo, string Codigo) ubicacion)
        {
            // GPS va como "lat,lon" sin escapar: la coma es valida en el path del API de Hotelbeds.
            if (ubicacion.Tipo == "GPS")
                return ubicacion.Codigo;

            return Uri.EscapeDataString(ubicacion.Codigo);
        }

        private async Task<(string Tipo, string Codigo)?> ObtenerUbicacionAsync(Ubicacion ubicacion, Busqueda peticion, IntegracionDTO credencial, string rol, CancellationToken tokenCancelacion)
        {
            if (ubicacion.EsIATA)
                return ("IATA", ubicacion.Codigo);

            if (ubicacion.EsHotel)
            {
                // Camino rápido: usa datos pre-resueltos antes del bloque paralelo (evita acceso a BD en búsqueda).
                if (!string.IsNullOrWhiteSpace(ubicacion.Coordenadas)
                    && ParsearCoordenadas(ubicacion.Coordenadas, out var latitudPre, out var longitudPre))
                {
                    return ("GPS", string.Create(CultureInfo.InvariantCulture, $"{latitudPre},{longitudPre}"));
                }

                if (!Guid.TryParse(ubicacion.Codigo, out var idHotel))
                {
                    _logger.ErrorLog(peticion.Referencia, peticion.IdBusqueda, "Busqueda", credencial.codigo, $"Hotelbeds: el codigo de hotel {ubicacion.Codigo} no es valido.");
                    return null;
                }

                var hotel = await _context.Hoteles.AsNoTracking()
                    .FirstOrDefaultAsync(h => h.IdHotel == idHotel, tokenCancelacion).ConfigureAwait(false);

                if (hotel == null)
                {
                    _logger.ErrorLog(peticion.Referencia, peticion.IdBusqueda, "Busqueda", credencial.codigo, $"Hotelbeds: no se encontro el hotel {ubicacion.Codigo}.");
                    return null;
                }

                if (!ParsearCoordenadas(hotel.Coordenadas, out var latitud, out var longitud))
                {
                    _logger.ErrorLog(peticion.Referencia, peticion.IdBusqueda, "Busqueda", credencial.codigo, $"Hotelbeds: el hotel {hotel.Nombre} no tiene coordenadas validas.");
                    return null;
                }

                return ("GPS", string.Create(CultureInfo.InvariantCulture, $"{latitud},{longitud}"));
            }

            _logger.ErrorLog(peticion.Referencia, peticion.IdBusqueda, "Busqueda", credencial.codigo,
                $"Hotelbeds: el {rol} {ubicacion.Codigo} no es IATA/HOTEL y no se soporta para construir la URL.");
            return null;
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

        private List<DisponibilidadDTO>? ProcesarRespuestaBusquedaAsync(string? json, Busqueda peticion, List<Trayecto> grupoTrayectos, IntegracionDTO credencial)
        {
            if (string.IsNullOrWhiteSpace(json))
                return null;

            if (grupoTrayectos.Count > 1)
            {
                _logger.ErrorLog(peticion.Referencia, peticion.IdBusqueda, "Busqueda", credencial.codigo,
                    $"Hotelbeds: la busqueda roundtrip del grupo {grupoTrayectos[0].Grupo} no esta soportada todavia; la disponibilidad del proveedor solo devuelve el tramo de ida.");
                return null;
            }

            var respuesta = Deserializar<HotelbedsBusquedaRs>(json);
            if (respuesta == null)
                return null;

            var servicios = respuesta.Services ?? new List<ServicioTrasladoHotelbedsRs>();
            if (servicios.Count == 0)
            {
                _logger.FinPeticionGds(peticion.Referencia, peticion.IdBusqueda, "Busqueda", credencial.codigo, 0,
                    "Hotelbeds: la respuesta no contiene servicios disponibles.");
                return new List<DisponibilidadDTO>();
            }

            return servicios.Select(s => MapearServicio(s, peticion, grupoTrayectos, credencial)).ToList();
        }

        private DisponibilidadDTO MapearServicio(ServicioTrasladoHotelbedsRs servicio, Busqueda peticion, List<Trayecto> grupoTrayectos, IntegracionDTO credencial)
        {
            var trayectoIda = grupoTrayectos.First();
            var trayectoVuelta = grupoTrayectos.Last();

            var importe = servicio.Price?.TotalAmount ?? 0m;
            var moneda = string.IsNullOrWhiteSpace(servicio.Price?.CurrencyId) ? peticion.Moneda : servicio.Price.CurrencyId;
            var pasajeros = peticion.Pasajeros.Sum(p => p.Cantidad);
            var horaInicio = FormatearHora(servicio.PickupInformation?.Time, trayectoIda.ObtenerHora());
            var horaSalida = FormatearHora(null, trayectoVuelta.ObtenerHora());

            var serviceId = servicio.ServiceId ?? servicio.Id?.ToString(CultureInfo.InvariantCulture) ?? Guid.NewGuid().ToString();
            var rateKey = servicio.RateKey ?? string.Empty;
            var vehicleName = servicio.Vehicle?.Name ?? string.Empty;
            var categoryName = servicio.Category?.Name ?? string.Empty;
            var nombre = $"{vehicleName} {categoryName}".Trim();
            if (string.IsNullOrWhiteSpace(nombre))
                nombre = CategoriaTraslado;

            var total = new TotalDTO(moneda, importe, 0m, importe);

            var tarifa = new TarifaDTO
            {
                Id = serviceId,
                IdPreReserva = Guid.NewGuid().ToString(),
                Category = CategoriaTraslado,
                Nombre = nombre,
                RangoEdad = string.Empty,
                CantidadAdultos = ContarPasajeros(peticion, TipoAdulto),
                CantidadNinos = ContarPasajeros(peticion, TipoNino),
                CantidadInfantes = ContarPasajeros(peticion, TipoInfante),
                DatosTarifa = new DatosTarifaDTO
                {
                    CodigoProducto = serviceId,
                    CodigoAuxiliar = rateKey,
                    TipoVehiculo = vehicleName,
                    CategoriaVehiculo = servicio.Category?.Name,
                    ImagenVehiculo = servicio.Content?.Images?.FirstOrDefault()?.Url,
                    DuracionViaje = ExtraerDetalleValor(servicio, "TRFTIME"),
                    EsperaMaxima = FormatearEsperaMaxima(servicio.Content?.SupplierTransferTimeInfo),
                    CantidadPasajeros = servicio.MaxPaxCapacity,
                    MaletasMaximas = ParsearEnteroDetalle(servicio, "LUGGAGE"),
                    HoraInicio = horaInicio,
                    PoliticasCancelacion = ExtraerPoliticasCancelacion(servicio),
                    Extras = ExtraerExtras(servicio, moneda)
                }
            };

            var auxiliares = new List<TpaDTO>
            {
                new TpaDTO("MonedaOrigen", moneda),
                new TpaDTO("ServiceId", serviceId),
                new TpaDTO("RateKey", rateKey),
                new TpaDTO("Direction", servicio.Direction ?? string.Empty),
                new TpaDTO("TransferType", servicio.TransferType ?? string.Empty)
            };

            return new DisponibilidadDTO
            {
                Source = credencial.CodigoIntegrador,
                SourceName = credencial.nombre,
                Id = Guid.NewGuid().ToString(),
                Auxiliares = auxiliares,
                Plan = nombre,
                Duracion = string.Empty,
                Tipo = servicio.TransferType?.ToUpperInvariant() switch { "PRIVATE" => "PRIVADO", "SHARED" => "COMPARTIDO", _ => string.Empty },
                FechaInicio = trayectoIda.FechaHora,
                FechaSalida = trayectoVuelta.FechaHora,
                Grupo = grupoTrayectos[0].Grupo,
                HoraInicio = horaInicio,
                HoraSalida = horaSalida,
                Imagen = servicio.Content?.Images?.FirstOrDefault()?.Url ?? string.Empty,
                Precio = new PrecioDTO(total, new List<PTCTotalDTO> { new PTCTotalDTO(TipoAdulto, pasajeros, total) }),
                Tarifas = new List<TarifaDTO> { tarifa }
            };
        }

        private static string? ExtraerDetalleValor(ServicioTrasladoHotelbedsRs servicio, string id)
        {
            return servicio.Content?.TransferDetailInfo?
                .FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase))?.Value;
        }

        private static int? ParsearEnteroDetalle(ServicioTrasladoHotelbedsRs servicio, string id)
        {
            var valor = ExtraerDetalleValor(servicio, id);
            return int.TryParse(valor, NumberStyles.Integer, CultureInfo.InvariantCulture, out var entero) ? entero : null;
        }

        private static string? FormatearEsperaMaxima(List<InfoTiempoRs>? tiempos)
        {
            if (tiempos == null || tiempos.Count == 0)
                return null;

            var tiempo = tiempos.FirstOrDefault(t => t.Value.HasValue) ?? tiempos.FirstOrDefault();
            if (tiempo == null)
                return null;

            var valor = tiempo.Value?.ToString(CultureInfo.InvariantCulture);
            if (string.IsNullOrWhiteSpace(valor))
                return null;

            var unidad = tiempo.Metric;
            return string.IsNullOrWhiteSpace(unidad) ? valor : $"{valor} {unidad}".Trim();
        }

        private static List<PoliticaCancelacionDTO>? ExtraerPoliticasCancelacion(ServicioTrasladoHotelbedsRs servicio)
        {
            var politicas = servicio.CancellationPolicies;
            if (politicas == null || politicas.Count == 0)
                return null;

            return politicas
                .Select(p => new PoliticaCancelacionDTO(p.From, null, null, null, p.Amount, p.CurrencyId, null, (p.Amount ?? 0m) == 0m))
                .ToList();
        }

        private static List<DatosExtraDTO>? ExtraerExtras(ServicioTrasladoHotelbedsRs servicio, string moneda)
        {
            var extras = servicio.Extras;
            if (extras == null || extras.Count == 0)
                return null;

            return extras
                .Select(e => new DatosExtraDTO
                {
                    Id = e.Code ?? string.Empty,
                    Descripcion = e.Type ?? string.Empty,
                    Importe = e.Amount,
                    Moneda = moneda,
                    Obligatorio = false,
                    PorPersona = false
                })
                .ToList();
        }

        private static string FormatearHora(string? valor, TimeSpan respaldo)
        {
            if (!string.IsNullOrWhiteSpace(valor) && DateTime.TryParse(valor, CultureInfo.InvariantCulture, DateTimeStyles.None, out var hora))
                return hora.ToString("HH:mm", CultureInfo.InvariantCulture);

            return respaldo.ToString(@"hh\:mm");
        }

        private static T? Deserializar<T>(string json)
        {
            try
            {
                return JsonSerializer.Deserialize<T>(json, OpcionesJson);
            }
            catch (JsonException)
            {
                return default;
            }
        }

        private static string ObtenerCredencial(IntegracionDTO credencial, string nombre)
        {
            return credencial.credencial.FirstOrDefault(c => c.nombre.Equals(nombre, StringComparison.CurrentCultureIgnoreCase))?.valor ?? string.Empty;
        }

        private static string ObtenerIdioma(IntegracionDTO credencial)
        {
            return credencial.credencial.FirstOrDefault(c => c.nombre.Equals("Idioma", StringComparison.CurrentCultureIgnoreCase))?.valor ?? IdiomaPorDefecto;
        }

        private static int ContarPasajeros(Busqueda peticion, string tipo)
        {
            return peticion.Pasajeros.Where(p => p.Tipo.Equals(tipo, StringComparison.OrdinalIgnoreCase)).Sum(p => p.Cantidad);
        }

        private static Dictionary<string, string> CrearHeaders(IntegracionDTO credencial)
        {
            var apiKey = credencial.Clave;
            var secret = ObtenerCredencial(credencial, "Secret");

            return new Dictionary<string, string>
            {
                { "Accept", "application/json" },
                { "Api-Key", apiKey },
                { "X-Signature", CalcularFirma(apiKey, secret) }
            };
        }

        private static string CalcularFirma(string apiKey, string secret)
        {
            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
            var firma = SHA256.HashData(Encoding.UTF8.GetBytes(apiKey + secret + timestamp));
            return Convert.ToHexStringLower(firma);
        }

        private async Task<ResponseTravelKitStatusDTO?> EjecutarPeticionAsync(
            Guid id, string referencia, string url, IntegracionDTO credencial, CancellationToken TokenCancelacion)
        {
            using var ctsTimeout = CancellationTokenSource.CreateLinkedTokenSource(TokenCancelacion);
            ctsTimeout.CancelAfter(TimeSpan.FromSeconds(TimeOutSegundos));

            return await _conexionesExternasRepositorio.PeticionExternaTravelKitAsync(
                id, referencia, credencial.codigo, null!, CrearHeaders(credencial), new List<string>(), url, "GET",
                ctsTimeout.Token, TimeOutSegundos, false).ConfigureAwait(false);
        }

        private async Task<ResponseTravelKitStatusDTO?> EjecutarPeticionAsync(
            Guid id, string referencia, string bodyJson, string url, string metodo,
            IntegracionDTO credencial, CancellationToken TokenCancelacion)
        {
            using var ctsTimeout = CancellationTokenSource.CreateLinkedTokenSource(TokenCancelacion);
            ctsTimeout.CancelAfter(TimeSpan.FromSeconds(TimeOutSegundos));

            var contenido = new StringContent(bodyJson, Encoding.UTF8, "application/json");

            return await _conexionesExternasRepositorio.PeticionExternaTravelKitAsync(
                id, referencia, credencial.codigo, contenido, CrearHeaders(credencial), new List<string>(), url, metodo,
                ctsTimeout.Token, TimeOutSegundos, false).ConfigureAwait(false);
        }

        private async Task<ResponseTravelKitStatusDTO?> EjecutarPeticionAsync(
            Guid id, string referencia, string url, string metodo, IntegracionDTO credencial, CancellationToken TokenCancelacion)
        {
            using var ctsTimeout = CancellationTokenSource.CreateLinkedTokenSource(TokenCancelacion);
            ctsTimeout.CancelAfter(TimeSpan.FromSeconds(TimeOutSegundos));

            return await _conexionesExternasRepositorio.PeticionExternaTravelKitAsync(
                id, referencia, credencial.codigo, null!, CrearHeaders(credencial), new List<string>(), url, metodo,
                ctsTimeout.Token, TimeOutSegundos, false).ConfigureAwait(false);
        }

        private static bool EsExitoso(HttpStatusCode codigo)
        {
            var valor = (int)codigo;
            return valor >= 200 && valor < 300;
        }

        private static string Truncar(string? valor)
        {
            if (string.IsNullOrEmpty(valor))
                return string.Empty;

            return valor.Length <= LongitudMaximaLog ? valor : valor.Substring(0, LongitudMaximaLog);
        }
    }
}
