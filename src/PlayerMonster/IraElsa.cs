using UnityEngine;

namespace JugadorMonstruo;

/// <summary>
/// Barra de ira de Elsa (0..1). Para ella sustituye a la barra de presencia.
///
/// - Sube con cada ladrido, pero solo si hay algún humano en su misma sala o a pocos metros
///   (la misma comprobación que la presencia): lejos de ellos, ladrar no sirve de nada.
/// - Baja cuando un humano la acaricia (la agarra). Es la forma de impedir que se transforme.
/// - No baja sola: Elsa puede quedarse escondida en un rincón de la sala e ir cargándola.
/// - Llena, el piloto puede transformarse. En forma grande se gasta y, al vaciarse, vuelve a ser pequeña.
///
/// Corre solo en el anfitrión. El valor llega al piloto en el hueco de la presencia (EstadoMonstruo.Presencia),
/// y a todos los demás a través del enfado del propio juego (ojos rojos, temblor, ladridos más graves).
/// </summary>
internal static class IraElsa
{
	/// <summary>Lo que sube cada ladrido con humanos cerca: 10 ladridos para llenarla.</summary>
	public const float PorLadrido = 0.1f;

	/// <summary>Lo que baja cada caricia: 4 caricias para calmarla del todo.</summary>
	public const float PorCaricia = 0.25f;

	/// <summary>Cuánto dura la forma grande con la barra llena.</summary>
	public const float SegundosEnGrande = 15f;

	public static float Nivel { get; private set; }

	public static bool Llena => Nivel >= 1f;

	public static void Reiniciar()
	{
		Nivel = 0f;
	}

	public static void Ladrido(bool humanosCerca)
	{
		if (humanosCerca)
		{
			Nivel = Mathf.Clamp01(Nivel + PorLadrido);
		}
	}

	public static void Caricia()
	{
		Nivel = Mathf.Clamp01(Nivel - PorCaricia);
		Plugin.Log.LogInfo($"Elsa: la han acariciado, ira {Nivel:P0}.");
	}

	/// <summary>Cada frame en forma grande. Devuelve true cuando se ha agotado.</summary>
	public static bool GastarEnGrande(float segundos)
	{
		Nivel = Mathf.MoveTowards(Nivel, 0f, segundos / SegundosEnGrande);
		return Nivel <= 0f;
	}
}
