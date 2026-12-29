using Naideth.Traslados.Api.Contratos.V1.Busquedas.Rq;
using Naideth.Traslados.Api.Contratos.V1.Busquedas.Rs;
using Naideth.Traslados.Aplicacion.Busquedas.DTO;
using Naideth.Traslados.Aplicacion.Busquedas.DTO.Rq;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;

namespace Naideth.Traslados.Api.Controllers.v1.Traslado.Extensiones.Busquedas
{
    internal static class TrasladoRequestExtensiones
    {
        internal static BusquedaDTO ToCrearBusquedaDTO(this BusquedaRequest peticion)
        {
            if (peticion.Trayectos is null || peticion.Trayectos.Count == 0)
                throw new Exception("Debe indicar al menos un trayecto.");

            foreach (var trayecto in peticion.Trayectos)
            {
                if (trayecto.Grupo.HasValue && trayecto.Grupo.Value < 1)
                    throw new Exception(
                        $"El grupo del trayecto {trayecto.Numero} debe ser mayor o igual a 1.");

                if (trayecto.Fecha < DateTime.Today)
                    throw new Exception(
                        $"La fecha del trayecto {trayecto.Numero} (grupo {trayecto.Grupo ?? 1}) ({trayecto.Fecha:yyyy-MM-dd}) no puede ser menor a la fecha actual.");

                if (!TimeSpan.TryParse(trayecto.Hora, out _))
                    throw new Exception(
                        $"La hora del trayecto {trayecto.Numero} (grupo {trayecto.Grupo ?? 1}) ({trayecto.Hora}) no es válida.");
            }

            var trayectos = peticion.Trayectos
                .OrderBy(t => t.Numero)
                .Select(t =>
                {
                    var grupo = t.Grupo ?? 1;
                    return new TrayectoDTO(
                        t.Numero,
                        grupo,
                        t.Fecha,
                        t.Hora,
                        new UbicacionDTO(t.IataOrigen.Origen, t.IataOrigen.Tipo),
                        new UbicacionDTO(t.IataDestino.Origen, t.IataDestino.Tipo));
                })
                .ToList();

            return new BusquedaDTO(
                peticion.Moneda,
                peticion.Referencia,
                peticion.Pasajeros.ToPasajerosPeticionDTO(),
                trayectos,
                peticion.Pagina ?? 1,
                peticion.RegistrosPagina ?? 5,
                peticion.Filtros?.ToFiltroResponseDTO());
                  
        }
         
           
        internal static List<PasajerosPeticionDTO> ToPasajerosPeticionDTO(this List<PasajerosPeticionRequest> peticion)
        {
            return peticion.Where(val=> val.Cantidad>0).Select(item => new PasajerosPeticionDTO(
                item.Tipo,
                item.Cantidad,
                item.Edades?? new List<int>(),
                item.Upgrade
                )).ToList();
        }
         
   


        public static string NormalizarNombreAereo(string texto)
        {
            if (string.IsNullOrWhiteSpace(texto))
                return texto;

            // Quitar acentos
            var normalized = texto.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder();

            foreach (var c in normalized)
            {
                var unicodeCategory = Char.GetUnicodeCategory(c);
                if (unicodeCategory != UnicodeCategory.NonSpacingMark)
                    sb.Append(c);
            }

            // Reglas típicas PNR
            return sb.ToString()
                     .Normalize(NormalizationForm.FormC)
                     .ToUpperInvariant()
                     .Replace("Ñ", "N")
                     .Replace("'", "")
                     .Replace("-", " ")
                     .Trim();
        }
          
   
        internal static FiltroOrdenamientoRequestDTO ToOrdenamientoDTO(this FiltroOrdenamientoRequest peticion)
        {  
            return new FiltroOrdenamientoRequestDTO(peticion.Columna, peticion.Ascendente);
        }

        internal static FiltroRequestDTO ToFiltroResponseDTO(this FiltroRequest? fil)
        {
            if (fil == null)
            {
                return new FiltroRequestDTO(
                    null, null, 0, null, null, false, null);
            }

            // 🔸 Procesar rangos con validación
            var precio = ParseFiltroRango(
                fil.Precio,
                "Precio",
                minPermitido: 0m
            );
              
            // 🔸 Limpiar listas (remover valores vacíos/null)
            var fuentes = fil.Fuentes?
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToList();
            var nombres = fil.Nombres?
             .Where(s => !string.IsNullOrWhiteSpace(s))
             .ToList();

            var tiposTraslado = fil.TiposTraslado?
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim().ToUpperInvariant())
                .Where(s => s == "PRIVADO" || s == "COMPARTIDO")
                .Distinct()
                .ToList();

            var categorias = fil.Categorias?
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim().ToUpperInvariant())
                .Distinct()
                .ToList();

            var ocupantes = fil.Ocupantes?
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim())
                .Distinct()
                .ToList();

            var maleteros = fil.Maleteros?
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim())
                .Distinct()
                .ToList();


            return new FiltroRequestDTO(
                precio,
                fuentes,
                fil.MarkUps??0,
                fil.Ordenamiento,
                nombres,
                fil.NoFormateo ?? false,
                tiposTraslado,
                categorias,
                ocupantes,
                maleteros
            );

        }
        private static FiltroPrecioRequestDTO? ParseFiltroRango(
      FiltroPrecioRequest? filtro,
      string nombreCampo,
      decimal? minPermitido = null,
      decimal? maxPermitido = null)
        {
            if (filtro == null)
                return null;

            var minimo = filtro.minimo;
            var maximo = filtro.maximo;

            // 🔸 Validar contra límites permitidos
            if (minimo.HasValue && minPermitido.HasValue && minimo.Value < minPermitido.Value)
                throw new ArgumentException(
                    $"{nombreCampo}: El valor mínimo {minimo.Value:N2} no puede ser menor que {minPermitido.Value:N2}"
                );

            if (minimo.HasValue && maxPermitido.HasValue && minimo.Value > maxPermitido.Value)
                throw new ArgumentException(
                    $"{nombreCampo}: El valor mínimo {minimo.Value:N2} no puede ser mayor que {maxPermitido.Value:N2}"
                );

            if (maximo.HasValue && minPermitido.HasValue && maximo.Value < minPermitido.Value)
                throw new ArgumentException(
                    $"{nombreCampo}: El valor máximo {maximo.Value:N2} no puede ser menor que {minPermitido.Value:N2}"
                );

            if (maximo.HasValue && maxPermitido.HasValue && maximo.Value > maxPermitido.Value)
                throw new ArgumentException(
                    $"{nombreCampo}: El valor máximo {maximo.Value:N2} no puede ser mayor que {maxPermitido.Value:N2}"
                );

            // 🔸 Validar coherencia del rango
            if (minimo.HasValue && maximo.HasValue && minimo.Value > maximo.Value)
                throw new ArgumentException(
                    $"{nombreCampo}: El valor mínimo ({minimo.Value:N2}) no puede ser mayor " +
                    $"que el máximo ({maximo.Value:N2})"
                );

            if (!minimo.HasValue && !maximo.HasValue)
                return null;

            return new FiltroPrecioRequestDTO(minimo, maximo);
        }


        internal static FiltroVariableRequestDTO ToVariableDTO(this FiltroVariableRequest? peticion)
        {
            return new FiltroVariableRequestDTO(peticion?.PenalidadInmediata);
        }


    }
}
