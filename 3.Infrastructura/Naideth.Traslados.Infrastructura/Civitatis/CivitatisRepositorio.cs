using Microsoft.EntityFrameworkCore;
using Naideth.Central.Dominio.Hoteles;
using Naideth.Traslados.Aplicacion.AppLoggers.Interfaces;
using Naideth.Traslados.Aplicacion.Busquedas.DTO.Rq;
using Naideth.Traslados.Aplicacion.Busquedas.DTO.Rs;
using Naideth.Traslados.Aplicacion.CacheRedis.Interfaces;
using Naideth.Traslados.Aplicacion.Cancelaciones.DTO;
using Naideth.Traslados.Aplicacion.Cancelaciones.DTO.Rs;
using Naideth.Traslados.Aplicacion.Componentes.Civitatis.Interfaces;
using Naideth.Traslados.Aplicacion.Comunes.DTO.Rq;
using Naideth.Traslados.Aplicacion.Comunes.DTO.Rs;
using Naideth.Traslados.Aplicacion.PreReservas.DTO.Rq;
using Naideth.Traslados.Aplicacion.Reservas.DTO.Rq;
using Naideth.Traslados.Aplicacion.Reservas.DTO.Rs;
using Naideth.Traslados.Aplicacion.ConexionesExternas.DTO;
using Naideth.Traslados.Aplicacion.ConexionesExternas.Interfaces;
using Naideth.Traslados.Dominio.Busquedas;
using Naideth.Traslados.Dominio.Estados;
using Naideth.Traslados.Dominio.Trayectos;
using Naideth.Traslados.Infrastructura.AccesoDatos.interfaces;
using Naideth.Traslados.Infrastructura.Civitatis.Models.Rq;
using Naideth.Traslados.Infrastructura.Civitatis.Models.Rs;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Naideth.Traslados.Infrastructura.Civitatis
{
    internal class CivitatisRepositorio : ICivitatisRepositorio
    {
        private readonly IApplicationDbContext _context;
        private readonly IConexionesExternasRepositorio _conexionesExternasRepositorio;
        private readonly IAppLoggerServicio _logger;
        private readonly ICacheRedisServicio _cacheServicio;

        private const string TipoUbicacionIATA = "IATA";
        private const string TipoUbicacionCoordenadas = "COORDINATES";
        private const string TipoServicioIda = "ONE_WAY";
        private const string TipoServicioIdaVuelta = "ROUND_TRIP";
        private const string TipoAdulto = "ADT";
        private const string RutaCotizar = "/transfers/quotes";
        private const string RutaAutenticacion = "/auth";
        private const string RutaReservar = "/transfers/bookings";
        private const string RutaConfirmarCarrito = "/cart/{0}/confirm";
        private const string RutaCancelarItems = "/bookings/{0}/items";
        private const string RutaDetallesReserva = "/bookings/transfers/{0}";
        private const string SufijoVersionV3 = "/v3";
        private const string SufijoVersionV2 = "/v2";
        private const int IntentosConfirmacionCarrito = 3;
        private const int EsperaReintentoConfirmacionSegundos = 2;
        private const string IdiomaPorDefecto = "ES";
        private const string PrefijoCacheCotizacion = "TRASLADO:CIV:Cotizacion:";
        private const string PrefijoCacheReserva = "TRASLADO:CIV:Reserva:";
        private const int TimeOutSegundos = 60;
        private const int LongitudMaximaComentarios = 500;
        private const string RutaBaseImagenesVehiculo = "https://f.civitatis.com/imagenes/traslados/700x327/";

        private static readonly TimeSpan TtlCachePorDefecto = TimeSpan.FromMinutes(30);
        private static readonly TimeSpan TtlCacheReserva = TimeSpan.FromDays(90);

        private static readonly JsonSerializerOptions OpcionesJson = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        };

        private static readonly JsonSerializerOptions OpcionesJsonReserva = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        };

        public CivitatisRepositorio(IApplicationDbContext context, IConexionesExternasRepositorio conexionesExternasRepositorio, IAppLoggerServicio logger, ICacheRedisServicio cacheServicio)
        {
            _context = context;
            _conexionesExternasRepositorio = conexionesExternasRepositorio;
            _logger = logger;
            _cacheServicio = cacheServicio;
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
                    _logger.ErrorLog(peticion.Referencia, idBusqueda, evento, credencial.codigo, "Civitatis requiere al menos un trayecto para la busqueda.");
                    return new ResponseDTO(Estado.ERROR, null);
                }

                // Cada grupo de trayectos se procesa como una cotizacion independiente;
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
                            _logger.ErrorLog(peticion.Referencia, idBusqueda, evento, credencial.codigo, $"Civitatis: no fue posible construir la cotizacion del grupo {numeroGrupo}.");
                            continue;
                        }

                        var dataJson = JsonSerializer.Serialize(rq, OpcionesJson);
                        var url = $"{credencial.EndPoint.TrimEnd('/')}{RutaCotizar}?currency={peticion.Moneda}&language={ObtenerIdioma(credencial)}";

                        _logger.FinPeticionGds(peticion.Referencia, idBusqueda, evento, credencial.codigo, 0, $"Inicio Peticion Civitatis COTIZAR (grupo {numeroGrupo}) = {dataJson}");

                        var respuesta = await EjecutarPeticionAsync(idBusqueda, peticion.Referencia, dataJson, url, "POST", credencial, TokenCancelacion).ConfigureAwait(false);

                        if (respuesta == null || respuesta.Status == false || respuesta.Ex != null)
                        {
                            var error = respuesta?.Ex?.Message ?? "Sin respuesta del proveedor";
                            _logger.ErrorLog(peticion.Referencia, idBusqueda, evento, credencial.codigo, $"Civitatis grupo {numeroGrupo}: {error}");
                            continue;
                        }

                        var disponibilidades = await ProcesarRespuestaBusquedaAsync(respuesta.Data?.ToString(), peticion, grupoTrayectos, credencial, TokenCancelacion).ConfigureAwait(false);
                        if (disponibilidades == null)
                        {
                            _logger.ErrorLog(peticion.Referencia, idBusqueda, evento, credencial.codigo, $"Civitatis grupo {numeroGrupo}: no fue posible interpretar la respuesta.");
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
                        _logger.ErrorLog(peticion.Referencia, idBusqueda, evento, credencial.codigo, $"Civitatis grupo {numeroGrupo}: {ex.Message}");
                    }
                }

                if (!algunGrupoProcesado)
                {
                    _logger.ErrorLog(peticion.Referencia, idBusqueda, evento, credencial.codigo, "Civitatis: ninguno de los grupos de la busqueda pudo procesarse.");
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

        public async Task<ResponseDTO> PreReservaAsync(PreReservaDTO peticion, Busqueda busqueda, IntegracionDTO credencial, string quoteId, CancellationToken TokenCancelacion)
        {
            const string evento = "PreReserva";
            var idBusqueda = peticion.IdBusqueda;
            var referencia = string.IsNullOrWhiteSpace(busqueda?.Referencia) ? idBusqueda.ToString() : busqueda.Referencia;

            if (credencial == null || string.IsNullOrWhiteSpace(quoteId))
                return new ResponseDTO(Estado.ERROR, null);

            var stopwatchTotal = Stopwatch.StartNew();

            try
            {
                var jsonCotizacion = await _cacheServicio.GetAsync<string>($"{PrefijoCacheCotizacion}{quoteId}", TokenCancelacion).ConfigureAwait(false);

                if (string.IsNullOrWhiteSpace(jsonCotizacion))
                {
                    _logger.ErrorLog(referencia, idBusqueda, evento, credencial.codigo, $"Civitatis: no se encontro la cotizacion {quoteId} en cache (pudo expirar). Se debe volver a cotizar.");
                    return new ResponseDTO(Estado.ERROR, null);
                }

                var cotizacion = Deserializar<CotizacionRs>(jsonCotizacion);

                if (cotizacion == null)
                {
                    _logger.ErrorLog(referencia, idBusqueda, evento, credencial.codigo, "Civitatis: la cotizacion en cache no pudo interpretarse.");
                    return new ResponseDTO(Estado.ERROR, null);
                }

                if (busqueda?.Trayectos == null || busqueda.Trayectos.Count == 0)
                {
                    _logger.ErrorLog(referencia, idBusqueda, evento, credencial.codigo, "Civitatis: no hay trayectos para reconstruir la pre-reserva.");
                    return new ResponseDTO(Estado.ERROR, null);
                }

                var disponibilidad = MapearCotizacion(cotizacion, busqueda, credencial);
                if (disponibilidad == null)
                {
                    _logger.ErrorLog(referencia, idBusqueda, evento, credencial.codigo, "Civitatis: no fue posible reconstruir la disponibilidad desde la cotizacion.");
                    return new ResponseDTO(Estado.ERROR, null);
                }

                stopwatchTotal.Stop();
                _logger.Respuesta(referencia, idBusqueda, evento, stopwatchTotal.Elapsed.TotalSeconds, 1);

                return new ResponseDTO(Estado.OK, new DisponibilidadesDTO(credencial.CodigoIntegrador, credencial.nombre, new List<DisponibilidadDTO> { disponibilidad }));
            }
            catch (OperationCanceledException)
            {
                return new ResponseDTO(Estado.ERROR, null);
            }
            catch (Exception ex)
            {
                _logger.ErrorLog(referencia, idBusqueda, evento, credencial.codigo, ex.Message);
                return new ResponseDTO(Estado.ERROR, null);
            }
        }

        private async Task<CotizarRq?> ObjetoPeticionBusquedaAsync(Busqueda peticion, List<Trayecto> grupoTrayectos, IntegracionDTO credencial, CancellationToken TokenCancelacion)
        {
            var trayectoIda = grupoTrayectos.First();
            var trayectoVuelta = grupoTrayectos.Last();
            var esIdaYVuelta = grupoTrayectos.Count > 1;

            var origen = await ObtenerUbicacionAsync(trayectoIda.Origen, peticion, credencial, TokenCancelacion).ConfigureAwait(false);
            var destino = await ObtenerUbicacionAsync(trayectoIda.Destino, peticion, credencial, TokenCancelacion).ConfigureAwait(false);

            if (origen == null || destino == null)
                return null;

            return new CotizarRq
            {
                Type = esIdaYVuelta ? TipoServicioIdaVuelta : TipoServicioIda,
                From = origen,
                To = destino,
                OutboundAt = trayectoIda.FechaHora.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
                InboundAt = esIdaYVuelta ? trayectoVuelta.FechaHora.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) : null,
                Passengers = peticion.Pasajeros.Sum(p => p.Cantidad)
            };
        }

        private async Task<UbicacionCotizarRq?> ObtenerUbicacionAsync(Ubicacion ubicacion, Busqueda peticion, IntegracionDTO credencial, CancellationToken TokenCancelacion)
        {
            if (ubicacion.EsIATA)
                return new UbicacionCotizarRq { Type = TipoUbicacionIATA, Value = ubicacion.Codigo };

            // Camino rápido: usa datos pre-resueltos antes del bloque paralelo (evita acceso a BD en búsqueda).
            if (ubicacion.EsHotel && !string.IsNullOrWhiteSpace(ubicacion.Coordenadas)
                && ParsearCoordenadas(ubicacion.Coordenadas, out var latitudPre, out var longitudPre))
            {
                return new UbicacionCotizarRq
                {
                    Type = TipoUbicacionCoordenadas,
                    Latitude = latitudPre,
                    Longitude = longitudPre,
                    AddressText = string.IsNullOrWhiteSpace(ubicacion.Nombre) ? ubicacion.Direccion : ubicacion.Nombre
                };
            }

            if (!Guid.TryParse(ubicacion.Codigo, out var idHotel))
                return null;

            var hotel = await _context.Hoteles.AsNoTracking()
                .FirstOrDefaultAsync(h => h.IdHotel == idHotel, TokenCancelacion).ConfigureAwait(false);

            if (hotel == null)
            {
                _logger.ErrorLog(peticion.Referencia, peticion.IdBusqueda, "Busqueda", credencial.codigo, $"Civitatis: no se encontro el hotel {ubicacion.Codigo}.");
                return null;
            }

            if (!ParsearCoordenadas(hotel.Coordenadas, out var latitud, out var longitud))
            {
                _logger.ErrorLog(peticion.Referencia, peticion.IdBusqueda, "Busqueda", credencial.codigo, $"Civitatis: el hotel {hotel.Nombre} no tiene coordenadas validas.");
                return null;
            }

            return new UbicacionCotizarRq
            {
                Type = TipoUbicacionCoordenadas,
                Latitude = latitud,
                Longitude = longitud,
                AddressText = string.IsNullOrWhiteSpace(hotel.Nombre) ? hotel.Direccion : hotel.Nombre
            };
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

        private static string ObtenerIdioma(IntegracionDTO credencial)
        {
            return credencial.credencial.FirstOrDefault(c => c.nombre.Equals("Idioma", StringComparison.CurrentCultureIgnoreCase))?.valor ?? IdiomaPorDefecto;
        }

        private async Task<string?> ObtenerTokenAutenticacionAsync(IntegracionDTO credencial, CancellationToken TokenCancelacion)
        {
            var cacheKey = $"TRASLADO:CIV:AuthToken:{credencial.Usuario}";

            var enCache = await _cacheServicio.GetAsync<string>(cacheKey, TokenCancelacion).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(enCache))
                return enCache;

            var dataJson = JsonSerializer.Serialize(new { username = credencial.Usuario, password = credencial.Clave }, OpcionesJsonReserva);
            var url = $"{ObtenerEndpointConfirmacion(credencial)}{RutaAutenticacion}";

            var respuesta = await _conexionesExternasRepositorio.PeticionExternaTravelKitAsync(
                Guid.Empty, "Autenticacion", credencial.codigo,
                new StringContent(dataJson, Encoding.UTF8, "application/json"),
                new Dictionary<string, string> { { "Accept", "application/json" } },
                new List<string>(), url, "POST", TokenCancelacion, TimeOutSegundos, false).ConfigureAwait(false);

            if (respuesta == null || respuesta.Status != true || respuesta.Ex != null)
                return null;

            var auth = Deserializar<AuthRs>(respuesta.Data?.ToString());
            if (string.IsNullOrWhiteSpace(auth?.Token))
                return null;

            var ttl = TimeSpan.FromMinutes(50);

            DateTimeOffset expiracion;
            if (DateTimeOffset.TryParse(auth.ExpiresIn, CultureInfo.InvariantCulture, DateTimeStyles.None, out expiracion) && expiracion > DateTimeOffset.UtcNow)
            {
                ttl = expiracion - DateTimeOffset.UtcNow - TimeSpan.FromMinutes(5);
                if (ttl <= TimeSpan.Zero)
                    ttl = TimeSpan.FromMinutes(50);
            }

            await _cacheServicio.SetAsync(cacheKey, auth.Token, ttl, TokenCancelacion).ConfigureAwait(false);

            return auth.Token;
        }

        private static Dictionary<string, string> CrearHeaders(string tokenAuth) => new Dictionary<string, string>
        {
            { "Authorization", $"bearer {tokenAuth}" },
            { "Accept", "application/json" }
        };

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

        private async Task<ResponseTravelKitStatusDTO?> EjecutarPeticionAsync(
            Guid id, string referencia, string? bodyJson, string url, string metodo,
            IntegracionDTO credencial, CancellationToken TokenCancelacion)
        {
            using var ctsTimeout = CancellationTokenSource.CreateLinkedTokenSource(TokenCancelacion);
            ctsTimeout.CancelAfter(TimeSpan.FromSeconds(TimeOutSegundos));

            var tokenAuth = await ObtenerTokenAutenticacionAsync(credencial, TokenCancelacion).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(tokenAuth))
                return new ResponseTravelKitStatusDTO { Status = false, Ex = new Exception("Civitatis: no fue posible autenticarse en POST /auth.") };

            var contenido = bodyJson == null ? null : new StringContent(bodyJson, Encoding.UTF8, "application/json");

            return await _conexionesExternasRepositorio.PeticionExternaTravelKitAsync(
                id, referencia, credencial.codigo, contenido!, CrearHeaders(tokenAuth), new List<string>(), url, metodo,
                ctsTimeout.Token, TimeOutSegundos, false).ConfigureAwait(false);
        }

        private async Task<List<DisponibilidadDTO>?> ProcesarRespuestaBusquedaAsync(string? json, Busqueda peticion, List<Trayecto> grupoTrayectos, IntegracionDTO credencial, CancellationToken TokenCancelacion)
        {
            if (string.IsNullOrWhiteSpace(json))
                return null;

            var respuesta = Deserializar<CotizarRs>(json);
            if (respuesta == null)
                return null;

            if (!string.IsNullOrWhiteSpace(respuesta.Error) || !string.IsNullOrWhiteSpace(respuesta.Message))
            {
                var detalle = string.Join(" | ", new[] { respuesta.Error, respuesta.Message }.Where(v => !string.IsNullOrWhiteSpace(v)));
                _logger.ErrorLog(peticion.Referencia, peticion.IdBusqueda, "Busqueda", credencial.codigo,
                    $"Civitatis rechazo la busqueda: {detalle}");
                return null;
            }

            var lista = new List<DisponibilidadDTO>();

            foreach (var cotizacion in respuesta.Quotes ?? new List<CotizacionRs>())
            {
                var disponibilidad = MapearCotizacion(cotizacion, peticion, grupoTrayectos, credencial);
                if (disponibilidad != null)
                    lista.Add(disponibilidad);
            }

            await CachearCotizacionesAsync(json, respuesta.Quotes, peticion, credencial, TokenCancelacion).ConfigureAwait(false);

            return lista;
        }

        private async Task CachearCotizacionesAsync(string json, List<CotizacionRs>? cotizaciones, Busqueda peticion, IntegracionDTO credencial, CancellationToken TokenCancelacion)
        {
            if (cotizaciones == null || cotizaciones.Count == 0)
                return;

            JsonDocument? documento;
            try
            {
                documento = JsonDocument.Parse(json);
            }
            catch (JsonException)
            {
                return;
            }

            using (documento)
            {
                if (!documento.RootElement.TryGetProperty("quotes", out var quotesElement) || quotesElement.ValueKind != JsonValueKind.Array)
                    return;

                var quotesCrudos = quotesElement.EnumerateArray().ToList();
                for (var i = 0; i < cotizaciones.Count && i < quotesCrudos.Count; i++)
                {
                    await CachearCotizacionAsync(quotesCrudos[i].GetRawText(), cotizaciones[i], peticion, credencial, TokenCancelacion).ConfigureAwait(false);
                }
            }
        }

        private async Task CachearCotizacionAsync(string jsonCotizacion, CotizacionRs cotizacion, Busqueda peticion, IntegracionDTO credencial, CancellationToken TokenCancelacion)
        {
            if (string.IsNullOrWhiteSpace(cotizacion.Id))
                return;

            var ttl = CalcularTtlCotizacion(cotizacion.ExpiresAt);
            if (ttl <= TimeSpan.Zero)
                return;

            try
            {
                await _cacheServicio.SetAsync($"{PrefijoCacheCotizacion}{cotizacion.Id}", jsonCotizacion, ttl, TokenCancelacion).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.ErrorLog(peticion.Referencia, peticion.IdBusqueda, "Busqueda", credencial.codigo, $"Civitatis: no fue posible cachear la cotizacion {cotizacion.Id}: {ex.Message}");
            }
        }

        private static TimeSpan CalcularTtlCotizacion(string? expiresAt)
        {
            if (string.IsNullOrWhiteSpace(expiresAt))
                return TtlCachePorDefecto;

            if (!DateTimeOffset.TryParse(expiresAt, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var expira))
                return TtlCachePorDefecto;

            var ttl = expira - DateTimeOffset.UtcNow;
            return ttl > TimeSpan.Zero ? ttl : TimeSpan.Zero;
        }

        // Sobrecarga legada para PreReserva: la busqueda llega filtrada con un solo grupo.
        private DisponibilidadDTO? MapearCotizacion(CotizacionRs cotizacion, Busqueda peticion, IntegracionDTO credencial)
            => MapearCotizacion(cotizacion, peticion, peticion.ObtenerGrupos().First(), credencial);

        private DisponibilidadDTO? MapearCotizacion(CotizacionRs cotizacion, Busqueda peticion, List<Trayecto> grupoTrayectos, IntegracionDTO credencial)
        {
            var segmentos = cotizacion.Segments ?? new List<TramoCotizacionRs>();
            var segmento = segmentos.FirstOrDefault();
            if (segmento == null)
                return null;

            var trayectoIda = grupoTrayectos.First();
            var trayectoVuelta = grupoTrayectos.Last();

            var importe = (cotizacion.Price?.Total?.Amount ?? 0) / 100m;
            var moneda = cotizacion.Price?.Total?.Currency ?? peticion.Moneda;
            var pasajeros = cotizacion.Passengers ?? peticion.Pasajeros.Sum(p => p.Cantidad);

            var horaInicio = FormatearHora(segmento.PickupAt, trayectoIda.ObtenerHora());
            var horaSalida = FormatearHora(segmentos.Last().PickupAt, trayectoVuelta.ObtenerHora());

            var imagen = ObtenerImagenVehiculo(segmento.Vehicle?.Images);
            var nombreConcepto = NombreConcepto(segmento);
            var beneficios = ExtraerBeneficios(segmento);
            var idCotizacion = cotizacion.Id ?? Guid.NewGuid().ToString();
            var total = new TotalDTO(moneda, importe, 0m, importe);

            var tarifa = new TarifaDTO
            {
                Id = idCotizacion,
                IdPreReserva = Guid.NewGuid().ToString(),
                Category = segmento.Service?.Category ?? string.Empty,
                Nombre = nombreConcepto,
                Beneficios = beneficios,
                RangoEdad = string.Empty,
                CantidadAdultos = pasajeros,
                CantidadNinos = 0,
                CantidadInfantes = 0,
                DatosTarifa = new DatosTarifaDTO
                {
                    TipoVehiculo = segmento.Vehicle?.Models?.FirstOrDefault(m => !string.IsNullOrWhiteSpace(m)) ?? segmento.Vehicle?.Category,
                    ModeloVehiculo = segmento.Vehicle?.Models?.FirstOrDefault(),
                    CategoriaVehiculo = segmento.Vehicle?.Category,
                    ImagenVehiculo = imagen,
                    CantidadPasajeros = segmento.Vehicle?.PaxCapacity,
                    MaletasMaximas = segmento.Vehicle?.BaggageCapacity?.LargeBags,
                    EsperaMaxima = segmento.WaitSurcharge?.Minutes?.ToString(CultureInfo.InvariantCulture),
                    HoraInicio = horaInicio,
                    PoliticasCancelacion = ExtraerPoliticasCancelacion(segmento),
                    Extras = ExtraerExtras(segmento, moneda)
                }
            };

            var auxiliares = new List<TpaDTO>
            {
                new TpaDTO("MonedaOrigen", moneda),
                new TpaDTO("ExpiraCotizacion", cotizacion.ExpiresAt ?? string.Empty)
            };

            var requisitos = segmentos.SelectMany(s => s.BookingRequirements ?? new List<string>()).Distinct().ToList();
            if (requisitos.Count > 0)
                auxiliares.Add(new TpaDTO("BookingRequirements", string.Join("|", requisitos)));

            return new DisponibilidadDTO
            {
                Source = credencial.CodigoIntegrador,
                SourceName = credencial.nombre,
                Id = Guid.NewGuid().ToString(),
                Auxiliares = auxiliares,
                Plan = nombreConcepto,
                Duracion = string.Empty,
                Tipo = segmento.Service?.Type?.ToUpperInvariant() switch { "PRIVATE" => "PRIVADO", "SHARED" => "COMPARTIDO", _ => string.Empty },
                FechaInicio = trayectoIda.FechaHora,
                FechaSalida = trayectoVuelta.FechaHora,
                Grupo = grupoTrayectos[0].Grupo,
                HoraInicio = horaInicio,
                HoraSalida = horaSalida,
                Imagen = imagen,
                Precio = new PrecioDTO(total, new List<PTCTotalDTO> { new PTCTotalDTO(TipoAdulto, pasajeros, total) }),
                Tarifas = new List<TarifaDTO> { tarifa }
            };
        }

        private static string ObtenerImagenVehiculo(List<string>? imagenes)
        {
            var imagen = imagenes?.FirstOrDefault();
            if (string.IsNullOrWhiteSpace(imagen))
                return string.Empty;

            return imagen.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? imagen
                : $"{RutaBaseImagenesVehiculo}{imagen}";
        }

        private static string FormatearHora(string? valor, TimeSpan respaldo)
        {
            if (!string.IsNullOrWhiteSpace(valor) && DateTime.TryParse(valor, CultureInfo.InvariantCulture, DateTimeStyles.None, out var hora))
                return hora.ToString("HH:mm", CultureInfo.InvariantCulture);

            return respaldo.ToString(@"hh\:mm");
        }

        private static string NombreConcepto(TramoCotizacionRs segmento)
        {
            if (!string.IsNullOrWhiteSpace(segmento.Label))
                return segmento.Label;

            var tipo = segmento.Service?.Type;
            var categoria = segmento.Vehicle?.Category ?? segmento.Service?.Category;

            return string.Join(" ", new[] { tipo, categoria }.Where(v => !string.IsNullOrWhiteSpace(v)));
        }

        private static List<BeneficiosDTO> ExtraerBeneficios(TramoCotizacionRs segmento)
        {
            var beneficios = new List<BeneficiosDTO>();

            if (segmento.Service?.MeetAndGreet == true)
                beneficios.Add(new BeneficiosDTO("Meet and Greet", "El conductor espera en el punto de recogida", "servicio"));

            if (segmento.Vehicle?.IsAdapted == true)
                beneficios.Add(new BeneficiosDTO("Adaptado PMR", "Vehiculo adaptado para movilidad reducida", "vehiculo"));

            if (segmento.CancellationPolicy?.FreeCancellationHours.HasValue == true)
                beneficios.Add(new BeneficiosDTO("Cancelacion gratuita", $"Cancelacion sin costo hasta {segmento.CancellationPolicy.FreeCancellationHours} horas antes", "politica"));

            if (segmento.WaitSurcharge != null)
                beneficios.Add(new BeneficiosDTO("Recargo por espera", $"Espera incluida de {segmento.WaitSurcharge.Minutes ?? 0} minutos", "espera"));

            return beneficios;
        }

        private static List<DatosExtraDTO>? ExtraerExtras(TramoCotizacionRs segmento, string monedaCotizacion)
        {
            var addons = segmento.AvailableAddons;
            if (addons == null || addons.Count == 0)
                return null;

            var extras = new List<DatosExtraDTO>();

            foreach (var addon in addons)
            {
                var importe = addon.Price?.Amount.HasValue == true
                    ? addon.Price.Amount.Value / 100m
                    : (decimal?)null;

                string? especificaciones = null;
                if (addon.Specs.HasValue)
                {
                    var specs = addon.Specs.Value;
                    if (specs.ValueKind != JsonValueKind.Undefined && specs.ValueKind != JsonValueKind.Null)
                    {
                        var texto = specs.GetRawText();
                        if (!string.Equals(texto, "{}", StringComparison.Ordinal))
                            especificaciones = texto;
                    }
                }

                extras.Add(new DatosExtraDTO
                {
                    Id = addon.Id ?? string.Empty,
                    Descripcion = addon.Description ?? string.Empty,
                    Importe = importe,
                    Moneda = addon.Price?.Currency ?? monedaCotizacion,
                    MaximoPermitido = addon.MaxAllowed,
                    Obligatorio = addon.IsMandatory == true,
                    Garantizado = addon.IsGuaranteed == true,
                    Especificaciones = especificaciones
                });
            }

            return extras;
        }

        private static List<PoliticaCancelacionDTO>? ExtraerPoliticasCancelacion(TramoCotizacionRs segmento)
        {
            var horas = segmento.CancellationPolicy?.FreeCancellationHours;
            if (!horas.HasValue)
                return null;

            return new List<PoliticaCancelacionDTO>
            {
                new PoliticaCancelacionDTO(null, null, null, null, null, null, $"Cancelacion gratuita hasta {horas} horas antes", true)
            };
        }

        public async Task<ReservaResponseDTO> ReservaAsync(ReservaDTO peticion, Busqueda busqueda, IntegracionDTO credencial, DisponibilidadDTO disponibilidadSeleccionada, CancellationToken TokenCancelacion)
        {
            const string evento = "Reserva";
            var idPreReserva = peticion.IdPreReserva;

            if (credencial == null)
                return new ReservaResponseDTO(Estado.ERROR, string.Empty, null);

            var quoteId = disponibilidadSeleccionada?.Tarifas?.FirstOrDefault()?.Id;
            if (string.IsNullOrWhiteSpace(quoteId))
            {
                _logger.ErrorLog(busqueda.Referencia, idPreReserva, evento, credencial.codigo, "Civitatis requiere una tarifa seleccionada (quoteId) para la reserva.");
                return new ReservaResponseDTO(Estado.ERROR, string.Empty, null);
            }

            var stopwatchTotal = Stopwatch.StartNew();

            try
            {
                var rq = await ObjetoPeticionReservaAsync(peticion, busqueda, credencial, quoteId, TokenCancelacion).ConfigureAwait(false);
                if (rq == null)
                    return new ReservaResponseDTO(Estado.ERROR, string.Empty, null);

                var dataJson = JsonSerializer.Serialize(rq, OpcionesJsonReserva);
                var url = $"{credencial.EndPoint.TrimEnd('/')}{RutaReservar}";

                _logger.FinPeticionGds(busqueda.Referencia, idPreReserva, evento, credencial.codigo, 0, $"Inicio Peticion Civitatis BOOK = {dataJson}");

                var respuesta = await EjecutarPeticionAsync(idPreReserva, busqueda.Referencia, dataJson, url, "POST", credencial, TokenCancelacion).ConfigureAwait(false);

                if (respuesta == null)
                {
                    _logger.ErrorLog(busqueda.Referencia, idPreReserva, evento, credencial.codigo, "Sin respuesta del proveedor.");
                    return new ReservaResponseDTO(Estado.ERROR, string.Empty, null);
                }

                var reserva = ProcesarRespuestaReserva(respuesta.Data?.ToString());
                if (reserva == null || string.IsNullOrWhiteSpace(reserva.CartId))
                {
                    var motivo = string.Join(" | ", new[] { reserva?.Error, reserva?.Message, respuesta.Ex?.Message }
                        .Where(v => !string.IsNullOrWhiteSpace(v)));
                    if (string.IsNullOrWhiteSpace(motivo))
                        motivo = "No fue posible confirmar la reserva en Civitatis.";
                    _logger.ErrorLog(busqueda.Referencia, idPreReserva, evento, credencial.codigo, motivo);
                    return new ReservaResponseDTO(Estado.ERROR, string.Empty, null);
                }

                var precioReserva = MapearPrecioReserva(reserva, credencial);
                if (precioReserva.Total.Valor == 0m)
                    _logger.ErrorLog(busqueda.Referencia, idPreReserva, evento, credencial.codigo,
                        "Civitatis: el precio de la reserva llego en 0. Revise la respuesta BOOK (price.total.amount).");
                var cartId = reserva.CartId!;

                var confirmacion = await ConfirmarCarritoAsync(cartId, peticion, busqueda, credencial, TokenCancelacion).ConfigureAwait(false);
                if (!confirmacion.Confirmado)
                {
                    _logger.ErrorLog(busqueda.Referencia, idPreReserva, evento, credencial.codigo, confirmacion.Motivo ?? "No fue posible confirmar el carrito en Civitatis.");
                    return new ReservaResponseDTO(Estado.ERROR, string.Empty, null);
                }

                var localizador = cartId;

                if (!string.IsNullOrWhiteSpace(confirmacion.BookingId))
                    _logger.FinPeticionGds(busqueda.Referencia, idPreReserva, evento, credencial.codigo, 0, $"Civitatis reserva confirmada bookingId={confirmacion.BookingId} cartId={cartId}");

                if (confirmacion.Respuesta != null)
                    await CachearConfirmacionAsync(cartId, confirmacion.Respuesta, credencial, TokenCancelacion).ConfigureAwait(false);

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
        }

        public async Task<CancelacionResponseDTO> CancelacionAsync(CancelacionDTO peticion, IntegracionDTO credencial, CancellationToken TokenCancelacion)
        {
            const string evento = "Cancelacion";

            if (credencial == null)
                return new CancelacionResponseDTO(Estado.ERROR, peticion.Source, peticion.Localizador, "Error Credenciales");

            if (string.IsNullOrWhiteSpace(peticion.Localizador))
                return new CancelacionResponseDTO(Estado.ERROR, peticion.Source, peticion.Localizador, "Civitatis: no hay localizador (cartId) para cancelar.");

            var stopwatchTotal = Stopwatch.StartNew();

            try
            {
                var url = $"{ObtenerEndpointConfirmacion(credencial)}{string.Format(RutaCancelarItems, Uri.EscapeDataString(peticion.Localizador))}";

                _logger.FinPeticionGds(peticion.Localizador, Guid.Empty, evento, credencial.codigo, 0, $"Inicio Peticion Civitatis CANCELAR = {url}");

                var respuesta = await EjecutarPeticionAsync(Guid.Empty, peticion.Localizador, null, url, "DELETE", credencial, TokenCancelacion).ConfigureAwait(false);

                if (respuesta == null)
                    return new CancelacionResponseDTO(Estado.ERROR, peticion.Source, peticion.Localizador, "Sin respuesta del proveedor al cancelar la reserva.");

                if (respuesta.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    var motivo = "La reserva no existe en Civitatis o ya fue cancelada.";
                    _logger.ErrorLog(peticion.Localizador, Guid.Empty, evento, credencial.codigo, motivo);
                    return new CancelacionResponseDTO(Estado.ERROR, peticion.Source, peticion.Localizador, motivo);
                }

                if (!EsExitoso(respuesta.StatusCode))
                {
                    string? bodyJson = respuesta.Data == null ? null : respuesta.Data.ToString();
                    var errorProveedor = ProcesarRespuestaConfirmacion(bodyJson);
                    var motivo = errorProveedor?.ErrorDescription
                        ?? errorProveedor?.Errors
                        ?? respuesta.Ex?.Message
                        ?? $"Civitatis respondio {(int)respuesta.StatusCode} al cancelar la reserva.";
                    _logger.ErrorLog(peticion.Localizador, Guid.Empty, evento, credencial.codigo, motivo);
                    return new CancelacionResponseDTO(Estado.ERROR, peticion.Source, peticion.Localizador, motivo);
                }

                var mensaje = await ObtenerMensajeCancelacionAsync(peticion.Localizador, credencial, TokenCancelacion).ConfigureAwait(false);

                stopwatchTotal.Stop();
                _logger.FinPeticionGds(peticion.Localizador, Guid.Empty, evento, credencial.codigo, stopwatchTotal.Elapsed.TotalSeconds, $"Fin Cancelacion Civitatis = {mensaje}");

                return new CancelacionResponseDTO(Estado.OK, peticion.Source, peticion.Localizador, mensaje);
            }
            catch (OperationCanceledException)
            {
                return new CancelacionResponseDTO(Estado.ERROR, peticion.Source, peticion.Localizador, "Cancelacion abortada");
            }
            catch (Exception ex)
            {
                _logger.ErrorLog(peticion.Localizador, Guid.Empty, evento, credencial.codigo, ex.Message);
                return new CancelacionResponseDTO(Estado.ERROR, peticion.Source, peticion.Localizador, ex.Message);
            }
            finally
            {
                stopwatchTotal.Stop();
            }
        }

        private async Task<ReservarRq?> ObjetoPeticionReservaAsync(ReservaDTO peticion, Busqueda busqueda, IntegracionDTO credencial, string quoteId, CancellationToken TokenCancelacion)
        {
            var trayectos = busqueda.Trayectos.OrderBy(t => t.Numero).ToList();
            if (trayectos.Count == 0)
            {
                _logger.ErrorLog(busqueda.Referencia, peticion.IdPreReserva, "Reserva", credencial.codigo, "Civitatis requiere al menos un trayecto para la reserva.");
                return null;
            }

            // Requisitos de cada tramo desde la cotizacion cacheada.
            var requisitos = await ObtenerRequisitosCotizacionAsync(quoteId, TokenCancelacion).ConfigureAwait(false);

            _logger.FinPeticionGds(busqueda.Referencia, peticion.IdPreReserva, "Reserva", credencial.codigo, 0,
                $"DIAG BOOK: quoteId={quoteId} | requisitos={(requisitos == null ? "NULL" : string.Join("|", requisitos.SelectMany(x => x)))} | numeroVuelo={peticion.NumeroVuelo ?? "(null)"}");

            var rq = new ReservarRq
            {
                QuoteId = quoteId,
                Holder = ObtenerTitular(peticion),
                OutboundDetails = await ObjetoDetallesTransferAsync(trayectos[0], requisitos?.ElementAtOrDefault(0), peticion.Observaciones, peticion.NumeroVuelo, peticion.Aerolinea, peticion.CiudadOrigenVuelo, busqueda, credencial, TokenCancelacion).ConfigureAwait(false)
            };

            if (trayectos.Count > 1)
            {
                rq.InboundDetails = await ObjetoDetallesTransferAsync(trayectos[1], requisitos?.ElementAtOrDefault(1), null, null, null, null, busqueda, credencial, TokenCancelacion).ConfigureAwait(false);
            }

            var addons = peticion.Pasajeros?
                .Where(p => p.Upgrade != null)
                .SelectMany(p => p.Upgrade)
                .Where(u => !string.IsNullOrWhiteSpace(u))
                .Distinct()
                .Select(u => new AddonReservarRq { Id = u, Quantity = 1 })
                .ToList();

            if (addons != null && addons.Count > 0)
                rq.Addons = addons;

            return rq;
        }

        private async Task<List<List<string>>?> ObtenerRequisitosCotizacionAsync(string quoteId, CancellationToken TokenCancelacion)
        {
            var jsonCotizacion = await _cacheServicio.GetAsync<string>($"{PrefijoCacheCotizacion}{quoteId}", TokenCancelacion).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(jsonCotizacion))
            {
                _logger.ErrorLog(quoteId, Guid.Empty, "Reserva", "CIV", $"Civitatis DIAG: cotizacion {quoteId} no encontrada en cache.");
                return null;
            }

            var cotizacion = Deserializar<CotizacionRs>(jsonCotizacion);
            if (cotizacion?.Segments == null)
                _logger.ErrorLog(quoteId, Guid.Empty, "Reserva", "CIV", $"Civitatis DIAG: cotizacion {quoteId} sin segmentos al deserializar.");

            return cotizacion?.Segments?.Select(s => s.BookingRequirements ?? new List<string>()).ToList();
        }

        private async Task<DetallesTransferReservarRq?> ObjetoDetallesTransferAsync(Trayecto trayecto, List<string>? requisitos, string? comentarios, string? numeroVuelo, string? aerolinea, string? ciudadOrigenVuelo, Busqueda busqueda, IntegracionDTO credencial, CancellationToken TokenCancelacion)
        {
            var detalles = new DetallesTransferReservarRq();

            var requiereVuelo = requisitos?.Any(r => r.Contains("flight", StringComparison.OrdinalIgnoreCase)) == true;

            if (requiereVuelo)
            {
                if (!string.IsNullOrWhiteSpace(numeroVuelo))
                {
                    detalles.Flight = new VueloReservarRq
                    {
                        FlightNumber = numeroVuelo,
                        Airline = aerolinea ?? string.Empty,
                        OriginCity = ciudadOrigenVuelo ?? string.Empty
                    };
                }
                else
                {
                    // El dominio de Traslados aun no transporta datos de vuelo; el proveedor validara el requisito.
                    _logger.ErrorLog(busqueda.Referencia, busqueda.IdBusqueda, "Reserva", credencial.codigo,
                        "Civitatis: el tramo requiere datos de vuelo y la peticion no los incluye; el proveedor podria rechazar la reserva.");
                }
            }

            var requiereUbicacion = requisitos?.Any(r => r.Contains("location", StringComparison.OrdinalIgnoreCase)) == true;
            var puntoHotel = trayecto.Destino.EsHotel ? trayecto.Destino : (trayecto.Origen.EsHotel ? trayecto.Origen : null);

            if (puntoHotel != null)
            {
                var descripcion = puntoHotel.Codigo;

                if (Guid.TryParse(puntoHotel.Codigo, out var idHotel))
                {
                    var hotel = await _context.Hoteles.AsNoTracking()
                        .FirstOrDefaultAsync(h => h.IdHotel == idHotel, TokenCancelacion).ConfigureAwait(false);

                    if (hotel != null && !string.IsNullOrWhiteSpace(hotel.Nombre))
                        descripcion = hotel.Nombre;
                }

                detalles.Location = new UbicacionReservarRq { Description = descripcion };
            }
            else if (requiereUbicacion)
            {
                detalles.Location = new UbicacionReservarRq { Description = $"{trayecto.Origen.Codigo} - {trayecto.Destino.Codigo}" };
            }

            if (!string.IsNullOrWhiteSpace(comentarios))
            {
                detalles.Comments = comentarios.Length > LongitudMaximaComentarios
                    ? comentarios.Substring(0, LongitudMaximaComentarios)
                    : comentarios;
            }

            _logger.FinPeticionGds(busqueda.Referencia, busqueda.IdBusqueda, "Reserva", credencial.codigo, 0,
                $"DIAG DETALLES: req={(requisitos == null ? "NULL" : string.Join(",", requisitos))} | contieneFlight={(requisitos?.Any(r => r.Contains("flight", StringComparison.OrdinalIgnoreCase)))} | vuelo={(detalles.Flight == null ? "NULL" : detalles.Flight.FlightNumber)}");

            return detalles.Location != null || detalles.Flight != null || !string.IsNullOrWhiteSpace(detalles.Comments) ? detalles : null;
        }

        private static HolderReservarRq ObtenerTitular(ReservaDTO peticion)
        {
            var holder = new HolderReservarRq
            {
                Email = peticion.Email ?? string.Empty,
                Phone = peticion.Telefono ?? string.Empty
            };

            var primerPasajero = peticion.Pasajeros?
                .FirstOrDefault(p => !string.IsNullOrWhiteSpace(p.Nombres) || !string.IsNullOrWhiteSpace(p.Apellidos));

            if (primerPasajero != null)
            {
                holder.FirstName = primerPasajero.Nombres ?? string.Empty;
                holder.LastName = primerPasajero.Apellidos ?? string.Empty;
                return holder;
            }

            if (!string.IsNullOrWhiteSpace(peticion.NombreContacto))
            {
                var partes = peticion.NombreContacto.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                holder.FirstName = partes.Length > 0 ? partes[0] : string.Empty;
                holder.LastName = partes.Length > 1 ? partes[1] : "-";
            }

            return holder;
        }

        private static ReservarRs? ProcesarRespuestaReserva(string? json)
            => Deserializar<ReservarRs>(json);

        private static PrecioReservaDTO MapearPrecioReserva(ReservarRs reserva, IntegracionDTO credencial)
        {
            var moneda = string.IsNullOrWhiteSpace(reserva.Price?.Total?.Currency) ? "EUR" : reserva.Price.Total.Currency;
            var valor = (reserva.Price?.Total?.Amount ?? 0) / 100m;
            var total = new TotalReservaDTO(moneda, valor, 0m, valor);

            return new PrecioReservaDTO(
                credencial.CodigoIntegrador,
                total,
                new List<PTCTotalResevaDTO> { new PTCTotalResevaDTO(TipoAdulto, 1, total) });
        }

        private async Task<ConfirmacionResultado> ConfirmarCarritoAsync(string cartId, ReservaDTO peticion, Busqueda busqueda, IntegracionDTO credencial, CancellationToken TokenCancelacion)
        {
            const string evento = "ConfirmarCarrito";
            var walletKey = ObtenerWalletKey(credencial);
            if (string.IsNullOrWhiteSpace(walletKey))
                return new ConfirmacionResultado(false, null, "Civitatis no tiene WalletKey configurada en las credenciales de la integracion.", null);

            var rq = new ConfirmarRq { WalletKey = walletKey };
            var dataJson = JsonSerializer.Serialize(rq, OpcionesJsonReserva);
            var url = $"{ObtenerEndpointConfirmacion(credencial)}{string.Format(RutaConfirmarCarrito, Uri.EscapeDataString(cartId))}";

            for (var intento = 1; intento <= IntentosConfirmacionCarrito; intento++)
            {
                _logger.FinPeticionGds(busqueda.Referencia, peticion.IdPreReserva, evento, credencial.codigo, 0, $"Inicio Peticion Civitatis CONFIRM (intento {intento}/{IntentosConfirmacionCarrito}) = {dataJson}");

                var respuesta = await EjecutarPeticionAsync(peticion.IdPreReserva, busqueda.Referencia, dataJson, url, "POST", credencial, TokenCancelacion).ConfigureAwait(false);

                if (respuesta == null)
                    return new ConfirmacionResultado(false, null, "Sin respuesta del proveedor al confirmar el carrito.", null);

                string? bodyJson = respuesta.Data == null ? null : respuesta.Data.ToString();
                var confirmacion = ProcesarRespuestaConfirmacion(bodyJson);

                if (respuesta.Status && confirmacion != null)
                    return new ConfirmacionResultado(true, confirmacion.BookingId, null, confirmacion);

                var confirmacionEnCurso = respuesta.StatusCode == System.Net.HttpStatusCode.Conflict
                    || confirmacion?.HttpStatus == 409
                    || confirmacion?.ErrorId == 57;

                if (confirmacionEnCurso && intento < IntentosConfirmacionCarrito)
                {
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(EsperaReintentoConfirmacionSegundos), TokenCancelacion).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return new ConfirmacionResultado(false, null, "Confirmacion cancelada mientras se esperaba el reintento del carrito en curso.", null);
                    }

                    continue;
                }

                var motivo = confirmacion?.ErrorDescription
                    ?? confirmacion?.Errors
                    ?? respuesta.Ex?.Message
                    ?? "No fue posible confirmar el carrito en Civitatis.";

                if (confirmacion?.ItemErrors is { Count: > 0 } itemErrors)
                    motivo += $" | itemErrors: {string.Join("; ", itemErrors.Select(i => i.Code ?? i.ItemId ?? string.Empty))}";

                return new ConfirmacionResultado(false, null, motivo, null);
            }

            return new ConfirmacionResultado(false, null, "El carrito ya tiene una confirmacion en curso: no fue posible completarla tras los reintentos.", null);
        }

        private static ConfirmarRs? ProcesarRespuestaConfirmacion(string? json)
            => Deserializar<ConfirmarRs>(json);

        private static string ObtenerEndpointConfirmacion(IntegracionDTO credencial)
        {
            var endpoint = (credencial.EndPoint ?? string.Empty).TrimEnd('/');

            if (endpoint.EndsWith(SufijoVersionV3, StringComparison.OrdinalIgnoreCase))
                return endpoint.Substring(0, endpoint.Length - SufijoVersionV3.Length) + SufijoVersionV2;

            return endpoint;
        }

        private static string ObtenerWalletKey(IntegracionDTO credencial)
        {
            var walletKey = credencial.credencial.FirstOrDefault(c =>
                c.nombre.Equals("WalletKey", StringComparison.OrdinalIgnoreCase) ||
                c.nombre.Equals("wallet_key", StringComparison.OrdinalIgnoreCase) ||
                c.nombre.Equals("Wallet", StringComparison.OrdinalIgnoreCase) ||
                c.nombre.Equals("Cartera", StringComparison.OrdinalIgnoreCase))?.valor;

            return string.IsNullOrWhiteSpace(walletKey) ? string.Empty : walletKey;
        }

        private sealed record ConfirmacionResultado(bool Confirmado, string? BookingId, string? Motivo, ConfirmarRs? Respuesta);

        private async Task CachearConfirmacionAsync(string cartId, ConfirmarRs confirmacion, IntegracionDTO credencial, CancellationToken TokenCancelacion)
        {
            try
            {
                var json = JsonSerializer.Serialize(confirmacion, OpcionesJsonReserva);
                await _cacheServicio.SetAsync($"{PrefijoCacheReserva}{cartId}", json, TtlCacheReserva, TokenCancelacion).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.ErrorLog(cartId, Guid.Empty, "Reserva", credencial.codigo, $"No fue posible cachear la confirmacion de Civitatis: {ex.Message}");
            }
        }

        private async Task<string> ObtenerMensajeCancelacionAsync(string cartId, IntegracionDTO credencial, CancellationToken TokenCancelacion)
        {
            const string mensajeBase = "Reserva cancelada correctamente en Civitatis.";

            try
            {
                var confirmacion = await ObtenerConfirmacionCacheadaAsync(cartId, TokenCancelacion).ConfigureAwait(false);
                var bookingId = string.IsNullOrWhiteSpace(confirmacion?.BookingId)
                    ? confirmacion?.Items?.FirstOrDefault()?.Id
                    : confirmacion.BookingId;

                if (string.IsNullOrWhiteSpace(bookingId))
                    return mensajeBase;

                var detalles = await ConsultarDetallesReservaAsync(bookingId, credencial, TokenCancelacion).ConfigureAwait(false);
                if (detalles == null || string.IsNullOrWhiteSpace(detalles.Status))
                    return mensajeBase;

                return $"{mensajeBase} Estado en proveedor: {detalles.Status}.";
            }
            catch (Exception ex)
            {
                _logger.ErrorLog(cartId, Guid.Empty, "Cancelacion", credencial.codigo, $"No fue posible verificar el estado tras cancelar: {ex.Message}");
                return mensajeBase;
            }
        }

        private async Task<ConfirmarRs?> ObtenerConfirmacionCacheadaAsync(string cartId, CancellationToken TokenCancelacion)
        {
            var json = await _cacheServicio.GetAsync<string>($"{PrefijoCacheReserva}{cartId}", TokenCancelacion).ConfigureAwait(false);
            return ProcesarRespuestaConfirmacion(json);
        }

        private async Task<DetallesReservaRs?> ConsultarDetallesReservaAsync(string bookingId, IntegracionDTO credencial, CancellationToken TokenCancelacion)
        {
            var url = $"{ObtenerEndpointConfirmacion(credencial)}{string.Format(RutaDetallesReserva, Uri.EscapeDataString(bookingId))}";

            _logger.FinPeticionGds(bookingId, Guid.Empty, "ConsultarDetallesReserva", credencial.codigo, 0, $"Inicio Peticion Civitatis DETALLES = {url}");

            var respuesta = await EjecutarPeticionAsync(Guid.Empty, bookingId, null, url, "GET", credencial, TokenCancelacion).ConfigureAwait(false);

            if (respuesta == null || !EsExitoso(respuesta.StatusCode))
                return null;

            string? bodyJson = respuesta.Data == null ? null : respuesta.Data.ToString();
            return ProcesarRespuestaDetallesReserva(bodyJson);
        }

        private static DetallesReservaRs? ProcesarRespuestaDetallesReserva(string? json)
            => Deserializar<DetallesReservaRs>(json) ?? Deserializar<List<DetallesReservaRs>>(json)?.FirstOrDefault();

        private static bool EsExitoso(System.Net.HttpStatusCode codigo)
        {
            var valor = (int)codigo;
            return valor >= 200 && valor < 300;
        }
    }
}
