using Azure;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Naideth.Traslados.Aplicacion.AppLoggers.Interfaces;
using Naideth.Traslados.Aplicacion.Busquedas.DTO;
using Naideth.Traslados.Aplicacion.Busquedas.DTO.Rs;
using Naideth.Traslados.Aplicacion.CacheRedis.Interfaces;
using Naideth.Traslados.Aplicacion.Ciudades.Interfaces;
using Naideth.Traslados.Aplicacion.Comunes.Interfaces;
using Naideth.Traslados.Aplicacion.Kernel;
using Naideth.Traslados.Aplicacion.PreReservas.DTO.Rs;
using Naideth.Traslados.Aplicacion.Reservas.DTO.Rq;
using Naideth.Traslados.Aplicacion.Reservas.DTO.Rs;
using Naideth.Traslados.Aplicacion.Reservas.Interfaces;
using Naideth.Traslados.Dominio.Busquedas;
using Naideth.Traslados.Dominio.Kernel.Exepciones;
using Naideth.Traslados.Dominio.Trayectos;
using Naideth.Central.Dominio.Aerolineas;
using Naideth.Central.Dominio.Aeropuertos;
using Naideth.Central.Dominio.Hoteles;
using Naideth.Central.Dominio.Kernel.Extensiones;
using Naideth.Central.Dominio.Paises;
using Naideth.Central.Dominio.TipoMaletas; 
using Newtonsoft.Json.Linq;
using NPOI.SS.Formula.Functions;
using Org.BouncyCastle.Ocsp;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Naideth.Traslados.Aplicacion.Componentes.INeedTours.Interfaces;
using Naideth.Traslados.Aplicacion.Componentes.Civitatis.Interfaces;
using Naideth.Traslados.Aplicacion.Componentes.Hotelbeds.Interfaces;
using Naideth.Traslados.Aplicacion.Componentes.Otium.Interfaces;
using Naideth.Traslados.Aplicacion.Componentes.Foundtrip.Interfaces;

namespace Naideth.Traslados.Aplicacion.Reservas
{
    public sealed class ReservaServicio : IReservaServicio
    {
        private readonly IComunRepositorio _comunRepositorio;

        //private readonly ITravelKitServicio _TravelKitServicio;
        private readonly IINeedToursServicio _INeedToursServicio;
        private readonly ICivitatisServicio _civitatisServicio;
        private readonly IOtiumServicio _otiumServicio;
        private readonly IFoundtripServicio _foundtripServicio;
        private readonly IHotelbedsServicio _hotelbedsServicio;
        private readonly ICacheRedisServicio _cacheServicio;
        private readonly IAppLoggerServicio _logger;
        private readonly ICiudadServicio _ciudadServicio;

        private static readonly SemaphoreSlim _semaphore = new SemaphoreSlim(100);
         

        public ReservaServicio(ICiudadServicio ciudadServicio, IComunRepositorio comunRepositorio, IINeedToursServicio ineedToursServicio, ICivitatisServicio civitatisServicio, IOtiumServicio otiumServicio, IFoundtripServicio foundtripServicio, IHotelbedsServicio hotelbedsServicio, ICacheRedisServicio cacheServicio, IAppLoggerServicio logger
        )
        {
            //_TravelKitServicio = travelKitServicioServicio;
            _INeedToursServicio = ineedToursServicio;
            _civitatisServicio = civitatisServicio;
            _otiumServicio = otiumServicio;
            _foundtripServicio = foundtripServicio;
            _hotelbedsServicio = hotelbedsServicio;
            _comunRepositorio = comunRepositorio;
            _cacheServicio = cacheServicio;
            _ciudadServicio = ciudadServicio;
            _logger = logger;
              

        }

        #region publicos 
        public async Task<ReservaResponseDTO> ReservaAsync(ReservaDTO peticion, CancellationToken TokenCancelacion)
        {

            ReservaResponseDTO result = null;
             
           
                var cacheKey = $"TRASLADO:PreReserva:{peticion.IdPreReserva}";

                //obtener cache de disponibilidades
                var cachedResult = await _cacheServicio.GetAsync<(DisponibilidadDTO disponibilidad, BusquedaDTO busqueda) > (cacheKey, TokenCancelacion).ConfigureAwait(false);
                 

                if (cachedResult.busqueda == null)
                { 
                    throw new CacheBusquedaNoEncontrada();
                }

                if (cachedResult.disponibilidad == null)
                {
                    _logger.ErrorLog(cachedResult.busqueda.referencia, peticion.IdPreReserva, "Reserva", string.Empty, "No hay disponibilidad cacheada para la pre-reserva.");
                    throw new DisponibilidadNoEncontrada();
                }

                string Source = string.Empty;

      
                if (cachedResult.disponibilidad != null)
                {
         
                  var disponibilidadSeleccionada = cachedResult.disponibilidad;
                     
                    Source = disponibilidadSeleccionada.Source;

                  var ListaCredenciales = await _comunRepositorio.CredencialesAsync(TokenCancelacion).ConfigureAwait(false);

                    if (ListaCredenciales == null) throw new CredencialesNoDisponibles();


                    var grupoDisponibilidad = cachedResult.disponibilidad?.Grupo ?? 0;
                    var trayectos = cachedResult.busqueda.trayectos
                        .Where(t => grupoDisponibilidad <= 0 || t.grupo == grupoDisponibilidad)
                        .Select(t => t.ToDominio())
                        .ToList();

                    var ubicacionIata = trayectos
                        .OrderBy(t => t.Numero)
                        .SelectMany(t => new[] { t.Destino, t.Origen })
                        .FirstOrDefault(u => u.EsIATA);

                    var pais = ubicacionIata != null
                        ? await _ciudadServicio.GetCiudadesPorIatasAsync(ubicacionIata.Codigo, TokenCancelacion).ConfigureAwait(false)
                        : string.Empty;

                    var busqueda = Busqueda.Crear(Guid.NewGuid(), trayectos, pais, cachedResult.busqueda.moneda, cachedResult.busqueda.referencia, false, cachedResult.busqueda.Filtros?.MarkUps ?? 0);

                    var noFormateo = cachedResult.busqueda.Filtros?.noFormateo ?? false;

                    var pasajeros = cachedResult.busqueda.pasajeros.Select(p =>
                        Pasajero.Crear(p.cantidad, p.tipo, p.edad, (p.upgrade != null ? new List<int> { p.upgrade.Value } : new List<int>()))
                    ).ToList();

                    busqueda.ListPasajeros(pasajeros);

                    result = Source switch
                        {
                            //"TravelKit" => await _TravelKitServicio.ReservaAsync(peticion, busqueda, cachedResult.disponibilidad, ListaCredenciales, TokenCancelacion).ConfigureAwait(false),
                            "INT" => await _INeedToursServicio.ReservaAsync(peticion, busqueda, cachedResult.disponibilidad, noFormateo, ListaCredenciales, TokenCancelacion).ConfigureAwait(false),
                            "CV" => await _civitatisServicio.ReservaAsync(peticion, busqueda, cachedResult.disponibilidad, noFormateo, ListaCredenciales, TokenCancelacion).ConfigureAwait(false),
                            "OTI" => await _otiumServicio.ReservaAsync(peticion, busqueda, cachedResult.disponibilidad, noFormateo, ListaCredenciales, TokenCancelacion).ConfigureAwait(false),
                            "FT" => await _foundtripServicio.ReservaAsync(peticion, busqueda, cachedResult.disponibilidad, noFormateo, ListaCredenciales, TokenCancelacion).ConfigureAwait(false),
                            "HBD" => await _hotelbedsServicio.ReservaAsync(peticion, busqueda, cachedResult.disponibilidad, noFormateo, ListaCredenciales, TokenCancelacion).ConfigureAwait(false),
                            _ => throw new ExepcionExternaMensaje($"No hay integrador configurado para la fuente {Source}")
                        };

                      
                 
                }
                
           
              
            return result;
        }

        #endregion publicos
    }
}
