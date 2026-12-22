using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Naideth.Traslados.Aplicacion.Busquedas.Kernel
{
    public static class CategoriaVehiculoHelper
    {
        private static readonly (string Codigo, string Nombre) Sedan = ("SEDAN", "Sedán");
        private static readonly (string Codigo, string Nombre) Compacto = ("COMPACTO", "Compacto");
        private static readonly (string Codigo, string Nombre) Economico = ("ECONOMICO", "Económico");
        private static readonly (string Codigo, string Nombre) Estandar = ("ESTANDAR", "Estándar");
        private static readonly (string Codigo, string Nombre) Suv = ("SUV", "SUV");
        private static readonly (string Codigo, string Nombre) Camioneta = ("CAMIONETA", "Camioneta");
        private static readonly (string Codigo, string Nombre) Convertible = ("CONVERTIBLE", "Convertible");
        private static readonly (string Codigo, string Nombre) Minivan = ("MINIVAN", "Miniván");
        private static readonly (string Codigo, string Nombre) Van = ("VAN", "Van");
        private static readonly (string Codigo, string Nombre) Minibus = ("MINIBUS", "Minibús");
        private static readonly (string Codigo, string Nombre) Microbus = ("MICROBUS", "Microbús");
        private static readonly (string Codigo, string Nombre) Autobus = ("AUTOBUS", "Autobús");
        private static readonly (string Codigo, string Nombre) Lujo = ("LUJO", "Lujo");
        private static readonly (string Codigo, string Nombre) Taxi = ("TAXI", "Taxi");

        private static readonly (string Codigo, string Nombre)[] CategoriasCanonicas =
        {
            Sedan, Compacto, Economico, Estandar, Suv, Camioneta, Convertible,
            Minivan, Van, Minibus, Microbus, Autobus, Lujo, Taxi
        };

        private static readonly (string[] Claves, (string Codigo, string Nombre) Categoria)[] ReglasPalabrasClave =
        {
            (new[] { "MINIVAN", "MINI VAN", "MONOVOLUMEN" }, Minivan),
            (new[] { "MINIBUS", "MINI BUS" }, Minibus),
            (new[] { "MICROBUS", "MICRO BUS", "MICRO" }, Microbus),
            (new[] { "CONVERTIBLE", "DESCAPOTABLE", "CABRIO", "CABRIOLET" }, Convertible),
            (new[] { "COMPACT", "COMPACTO" }, Compacto),
            (new[] { "ECONOMY", "ECONOMIC", "ECONOMICO" }, Economico),
            (new[] { "STANDARD", "ESTANDAR" }, Estandar),
            (new[] { "LUXURY", "LUJO", "PREMIUM", "PRESTIGE", "EXECUTIVE", "LIMUSINA", "LIMOUSINE" }, Lujo),
            (new[] { "COACH", "AUTOCAR", "AUTOBUS", "PULLMAN", "BUS" }, Autobus),
            (new[] { "SUV", "4X4", "TODO TERRENO", "TODOTERRENO", "SUBURBAN" }, Suv),
            (new[] { "SEDAN", "SALOON", "BERLINA", "TURISMO" }, Sedan),
            (new[] { "VAN", "FURGONETA", "FURGON" }, Van),
            (new[] { "CAMIONETA", "PICKUP", "PICK UP" }, Camioneta),
            (new[] { "TAXI", "CAB" }, Taxi)
        };

        private static readonly IReadOnlyDictionary<string, (string Codigo, string Nombre)> MapaCodigos = ConstruirMapaCodigos();

        private static readonly HashSet<string> CategoriasIgnoradas = new(StringComparer.Ordinal) { "REGULAR" };

        public static (string Codigo, string Nombre) Normalizar(string? categoria, string? tipoVehiculo, string? modelo)
        {
            var categoriaNormalizada = NormalizarTexto(categoria);

            if (categoriaNormalizada.Length > 0 && MapaCodigos.TryGetValue(categoriaNormalizada, out var conocida))
                return conocida;

            var derivada = DerivarPorPalabrasClave(NormalizarTexto($"{categoria} {tipoVehiculo} {modelo}"));
            if (derivada != null)
                return derivada.Value;

            if (categoriaNormalizada.Length > 0 && !CategoriasIgnoradas.Contains(categoriaNormalizada))
                return (categoriaNormalizada, LimpiarLegible(categoria!));

            var tipoNormalizado = NormalizarTexto(tipoVehiculo);
            if (tipoNormalizado.Length > 0)
                return (tipoNormalizado, LimpiarLegible(tipoVehiculo!));

            return ("OTROS", "Otros");
        }

        public static int Orden(string codigo)
        {
            for (var i = 0; i < CategoriasCanonicas.Length; i++)
            {
                if (CategoriasCanonicas[i].Codigo == codigo)
                    return i;
            }

            return int.MaxValue;
        }

        private static IReadOnlyDictionary<string, (string Codigo, string Nombre)> ConstruirMapaCodigos()
        {
            var mapa = new Dictionary<string, (string Codigo, string Nombre)>(StringComparer.Ordinal);

            foreach (var (codigo, nombre) in CategoriasCanonicas)
                mapa[codigo] = (codigo, nombre);

            void Agregar(string alias, (string Codigo, string Nombre) categoria) => mapa[alias] = categoria;

            // Aliases y códigos conocidos de proveedores (Hotelbeds, Civitatis, INeedTours, Foundtrip, Otium)
            Agregar("SEDAN", Sedan);
            Agregar("BERLINA", Sedan);
            Agregar("SALOON", Sedan);
            Agregar("TURISMO", Sedan);

            Agregar("COMPACTO", Compacto);
            Agregar("COMPACT", Compacto);

            Agregar("ECONOMICO", Economico);
            Agregar("ECONOMIC", Economico);
            Agregar("ECONOMY", Economico);

            Agregar("ESTANDAR", Estandar);
            Agregar("STANDARD", Estandar);

            Agregar("SUV", Suv);
            Agregar("4X4", Suv);
            Agregar("SUBURBAN", Suv);

            Agregar("CAMIONETA", Camioneta);
            Agregar("PICKUP", Camioneta);
            Agregar("PICK UP", Camioneta);

            Agregar("CONVERTIBLE", Convertible);
            Agregar("DESCAPOTABLE", Convertible);
            Agregar("CABRIO", Convertible);
            Agregar("CABRIOLET", Convertible);

            Agregar("MINIVAN", Minivan);
            Agregar("MINI VAN", Minivan);
            Agregar("MONOVOLUMEN", Minivan);

            Agregar("VAN", Van);
            Agregar("FURGONETA", Van);
            Agregar("FURGON", Van);

            Agregar("MINIBUS", Minibus);
            Agregar("MINI BUS", Minibus);

            Agregar("MICROBUS", Microbus);
            Agregar("MICRO", Microbus);

            Agregar("AUTOBUS", Autobus);
            Agregar("AUTOCAR", Autobus);
            Agregar("BUS", Autobus);
            Agregar("COACH", Autobus);
            Agregar("PULLMAN", Autobus);

            Agregar("LUJO", Lujo);
            Agregar("LUXURY", Lujo);
            Agregar("PREMIUM", Lujo);
            Agregar("PRESTIGE", Lujo);
            Agregar("EXECUTIVE", Lujo);
            Agregar("LIMUSINA", Lujo);
            Agregar("LIMOUSINE", Lujo);

            Agregar("TAXI", Taxi);
            Agregar("CAB", Taxi);

            return mapa;
        }

        private static (string Codigo, string Nombre)? DerivarPorPalabrasClave(string textoNormalizado)
        {
            if (string.IsNullOrWhiteSpace(textoNormalizado))
                return null;

            foreach (var (claves, categoria) in ReglasPalabrasClave)
            {
                foreach (var clave in claves)
                {
                    if (Regex.IsMatch(textoNormalizado, $@"\b{Regex.Escape(clave)}\b"))
                        return categoria;
                }
            }

            return null;
        }

        private static string NormalizarTexto(string? texto)
        {
            if (string.IsNullOrWhiteSpace(texto))
                return string.Empty;

            var sinAcentos = texto.Normalize(NormalizationForm.FormD)
                .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                .ToArray();

            var builder = new StringBuilder(sinAcentos.Length);
            foreach (var c in sinAcentos)
                builder.Append(char.IsLetterOrDigit(c) || char.IsWhiteSpace(c) ? c : ' ');

            return Regex.Replace(builder.ToString().Trim().ToUpperInvariant(), @"\s+", " ");
        }

        private static string LimpiarLegible(string texto)
        {
            var limpio = Regex.Replace(texto.Trim(), @"\s+", " ");
            return limpio.Length > 0 ? limpio : "Otros";
        }
    }
}
