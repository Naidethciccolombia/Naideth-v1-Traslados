using Naideth.Traslados.Aplicacion.AppLoggers.Interfaces;
using Naideth.Traslados.Aplicacion.Busquedas.DTO;
using Naideth.Traslados.Aplicacion.Busquedas.DTO.Rq;
using Naideth.Traslados.Aplicacion.Busquedas.DTO.Rs;
using Naideth.Traslados.Aplicacion.Componentes.Hotelbeds.Interfaces;
using Naideth.Traslados.Aplicacion.Comunes.DTO.Rq;
using Naideth.Traslados.Aplicacion.Kernel;
using Naideth.Traslados.Aplicacion.Cancelaciones.DTO;
using Naideth.Traslados.Aplicacion.Cancelaciones.DTO.Rs;
using Naideth.Traslados.Aplicacion.PreReservas.DTO.Rq;
using Naideth.Traslados.Aplicacion.PreReservas.DTO.Rs;
using Naideth.Traslados.Aplicacion.Reservas.DTO.Rq;
using Naideth.Traslados.Aplicacion.Reservas.DTO.Rs;
using Naideth.Traslados.Dominio.Busquedas;
using Naideth.Traslados.Dominio.Estados;
using Naideth.Traslados.Dominio.Kernel.Exepciones;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Naideth.Traslados.Aplicacion.Componentes.Hotelbeds
{
    public sealed class HotelbedsServicio : IHotelbedsServicio
    {
        private readonly IHotelbedsRepositorio _hotelbedsRepositorio;
        private readonly IAppLoggerServicio _logger;
        private readonly MetodosComunes _comunes;
        private const string CodigoIntegracion = "HBD";

        public HotelbedsServicio(IHotelbedsRepositorio hotelbedsRepositorio, IAppLoggerServicio logger, MetodosComunes comunes)
        {
            _hotelbedsRepositorio = hotelbedsRepositorio;
            _logger = logger;
            _comunes = comunes;
        }

        public async Task<BusquedaResponseDTO> BusquedaAsync(Busqueda peticion, List<IntegracionDTO> listaCredenciales, FiltroRequestDTO? filtros, CancellationToken tokenCancelacion)
        {
            var idBusqueda = peticion.IdBusqueda;
            var stopwatch = Stopwatch.StartNew();

            var credencial = listaCredenciales?
                .FirstOrDefault(cr => cr.CodigoIntegrador == CodigoIntegracion);

            const string evento = "Busqueda";

            if (credencial == null)
            {
                _logger.CredencialesNoEncontradas(peticion.Referencia, idBusqueda, evento, CodigoIntegracion);
                return new BusquedaResponseDTO(Estado.ERROR, null);
            }

            var swRepo = Stopwatch.StartNew();

            var resultado = await _hotelbedsRepositorio.BusquedaAsync(peticion, credencial, filtros, tokenCancelacion).ConfigureAwait(false);
            swRepo.Stop();
            _logger.TiempoRepositorio(peticion.Referencia, idBusqueda, evento, CodigoIntegracion, swRepo.Elapsed.TotalSeconds);

            if (resultado?.Estado == Estado.OK)
            {
                try
                {
                    var disponibilidades = await _comunes.FormateadoTariff(
                        resultado.Data.Disponibilidades,
                        peticion.Moneda,
                        peticion.MarkUps,
                        filtros?.noFormateo ?? false,
                        tokenCancelacion).ConfigureAwait(false);

                    resultado = new ResponseDTO(
                        resultado.Estado,
                        new DisponibilidadesDTO(
                            resultado.Data.Source,
                            resultado.Data.SourceName,
                            disponibilidades
                        ));
                }
                catch (ExepcionConvitiendoTrm)
                {
                    _logger.ErrorLog(peticion.Referencia, idBusqueda, evento, CodigoIntegracion,
                        $"Hotelbeds: sin TRM para convertir {peticion.Moneda}. Se devuelven los precios en la moneda del proveedor.");
                }
                catch (Exception ex)
                {
                    _logger.ErrorLog(peticion.Referencia, idBusqueda, evento, CodigoIntegracion, $"Error formateando tarifas Hotelbeds: {ex}");
                    return new BusquedaResponseDTO(Estado.ERROR, null);
                }
            }

            stopwatch.Stop();

            _logger.FinIntegracion(peticion.Referencia, idBusqueda, evento, CodigoIntegracion, stopwatch.Elapsed.TotalSeconds);

            return new BusquedaResponseDTO(resultado.Estado, resultado.Data);
        }

        public Task<PreReservaResponseDTO> PreReservaAsync(PreReservaDTO peticion, Busqueda busqueda, CacheDTO cachedResult, bool noFormateo, List<IntegracionDTO> listaCredenciales, CancellationToken tokenCancelacion)
        {
            const string evento = "PreReserva";
            var idBusqueda = peticion.IdBusqueda;
            var referencia = string.IsNullOrWhiteSpace(busqueda?.Referencia) ? idBusqueda.ToString() : busqueda.Referencia;
            var stopwatch = Stopwatch.StartNew();

            var credencial = listaCredenciales?
                .FirstOrDefault(cr => cr.CodigoIntegrador == CodigoIntegracion);

            if (credencial == null)
            {
                _logger.CredencialesNoEncontradas(referencia, idBusqueda, evento, CodigoIntegracion);
                return Task.FromResult(new PreReservaResponseDTO(Estado.ERROR, null));
            }

            var disponibilidadSeleccionada = cachedResult?.disponibilidades?.FirstOrDefault(r => r.Id == peticion.IdTarifa.ToString());

            if (disponibilidadSeleccionada == null)
            {
                _logger.ErrorLog(referencia, idBusqueda, evento, CodigoIntegracion, $"Hotelbeds: no se encontro la disponibilidad {peticion.IdTarifa} en el cache de la busqueda.");
                return Task.FromResult(new PreReservaResponseDTO(Estado.ERROR, null));
            }

            _logger.ConfirmacionLog(referencia, idBusqueda, evento, CodigoIntegracion, $"Hotelbeds: pre-reserva solo desde cache (IdTarifa={peticion.IdTarifa}). No se llama al proveedor; la disponibilidad ya viene formateada de la busqueda.");

            stopwatch.Stop();
            _logger.FinIntegracion(referencia, idBusqueda, evento, CodigoIntegracion, stopwatch.Elapsed.TotalSeconds);

            return Task.FromResult(new PreReservaResponseDTO(
                Estado.OK,
                new DisponibilidadesDTO(
                    disponibilidadSeleccionada.Source,
                    disponibilidadSeleccionada.SourceName,
                    new List<DisponibilidadDTO> { disponibilidadSeleccionada }
                )));
        }

        public async Task<ReservaResponseDTO> ReservaAsync(ReservaDTO peticion, Busqueda busqueda, DisponibilidadDTO cachedResult, bool noFormateo, List<IntegracionDTO> listaCredenciales, CancellationToken tokenCancelacion)
        {
            const string evento = "Reserva";
            var idPreReserva = peticion.IdPreReserva;
            var referencia = string.IsNullOrWhiteSpace(busqueda?.Referencia) ? idPreReserva.ToString() : busqueda.Referencia;
            var stopwatch = Stopwatch.StartNew();

            var credencial = listaCredenciales?
                .FirstOrDefault(cr => cr.CodigoIntegrador == CodigoIntegracion);

            if (credencial == null)
            {
                _logger.CredencialesNoEncontradas(referencia, idPreReserva, evento, CodigoIntegracion);
                return new ReservaResponseDTO(Estado.ERROR, string.Empty, null);
            }

            if (cachedResult == null)
            {
                _logger.ErrorLog(referencia, idPreReserva, evento, CodigoIntegracion, "Hotelbeds: no hay pre-reserva cacheada para confirmar (cache miss).");
                return new ReservaResponseDTO(Estado.ERROR, string.Empty, null);
            }

            ReservaResponseDTO? resultado = null;

            try
            {
                var swRepo = Stopwatch.StartNew();

                resultado = await _hotelbedsRepositorio.ReservaAsync(peticion, busqueda, credencial, cachedResult, tokenCancelacion).ConfigureAwait(false);
                swRepo.Stop();
                _logger.TiempoRepositorio(referencia, idPreReserva, evento, CodigoIntegracion, swRepo.Elapsed.TotalSeconds);

                if (resultado == null || resultado.Estado != Estado.OK)
                {
                    _logger.ErrorLog(referencia, idPreReserva, evento, CodigoIntegracion, "Hotelbeds: no fue posible confirmar la reserva.");
                    return new ReservaResponseDTO(Estado.ERROR, string.Empty, null);
                }

                if (resultado.Precio == null)
                {
                    _logger.ErrorLog(referencia, idPreReserva, evento, CodigoIntegracion, "Hotelbeds: la reserva se confirmo pero no se pudo extraer el precio.");
                    return new ReservaResponseDTO(Estado.ERROR, string.Empty, null);
                }

                var disponibilidades = await _comunes.FormateadoTariffReserva(
                    resultado,
                    cachedResult.Precio.Total.Moneda,
                    busqueda.MarkUps,
                    noFormateo,
                    tokenCancelacion).ConfigureAwait(false);

                stopwatch.Stop();
                _logger.FinIntegracion(referencia, idPreReserva, evento, CodigoIntegracion, stopwatch.Elapsed.TotalSeconds);

                return disponibilidades;
            }
            catch (ExepcionConvitiendoTrm)
            {
                _logger.ErrorLog(referencia, idPreReserva, evento, CodigoIntegracion,
                    $"Hotelbeds: sin TRM para convertir {cachedResult?.Precio?.Total?.Moneda}. Se devuelve la reserva en la moneda del proveedor.");
                return resultado ?? new ReservaResponseDTO(Estado.ERROR, string.Empty, null);
            }
            catch (Exception ex)
            {
                _logger.ErrorLog(referencia, idPreReserva, evento, CodigoIntegracion, $"Hotelbeds: error en reserva: {ex.Message}");
            }

            return new ReservaResponseDTO(Estado.ERROR, string.Empty, null);
        }

        public async Task<CancelacionResponseDTO> CancelacionAsync(CancelacionDTO peticion, List<IntegracionDTO> listaCredenciales, CancellationToken tokenCancelacion)
        {
            const string evento = "Cancelacion";
            var stopwatch = Stopwatch.StartNew();

            var credencial = listaCredenciales?
                .FirstOrDefault(cr => cr.CodigoIntegrador == CodigoIntegracion);

            if (credencial == null)
            {
                _logger.CredencialesNoEncontradas(peticion.Localizador, Guid.Empty, evento, CodigoIntegracion);
                return new CancelacionResponseDTO(Estado.ERROR, peticion.Source, peticion.Localizador, "Error Credenciales");
            }

            try
            {
                var swRepo = Stopwatch.StartNew();

                var resultado = await _hotelbedsRepositorio.CancelacionAsync(peticion, credencial, tokenCancelacion).ConfigureAwait(false);
                swRepo.Stop();
                _logger.TiempoRepositorio(peticion.Localizador, Guid.Empty, evento, CodigoIntegracion, swRepo.Elapsed.TotalSeconds);

                if (resultado == null)
                    return new CancelacionResponseDTO(Estado.ERROR, peticion.Source, peticion.Localizador, "Error");

                stopwatch.Stop();
                _logger.FinIntegracion(peticion.Localizador, Guid.Empty, evento, CodigoIntegracion, stopwatch.Elapsed.TotalSeconds);

                return resultado;
            }
            catch (Exception ex)
            {
                _logger.ErrorLog(peticion.Localizador, Guid.Empty, evento, CodigoIntegracion, $"Hotelbeds: error en cancelacion: {ex.Message}");
            }

            return new CancelacionResponseDTO(Estado.ERROR, peticion.Source, peticion.Localizador, "Error");
        }
    }
}
