using HarmonyLib;
using Photon.Pun;
using UnityEngine;

namespace JugadorMonstruo.Parches;

/// <summary>
/// Upscream (EnemyUpscream): se acerca a un jugador y le grita a la cara. Su ataque es el original:
/// la víctima queda inmovilizada mirándolo y sale despedida por los aires.
///
/// A diferencia de los demás parches, aquí el Update original sí se ejecuta. El "ataque" vive en un
/// bloque de ese Update que corre en TODOS los clientes (bloquea los controles de la víctima, le gira
/// la cámara hacia el monstruo y dispara la animación cuyo evento la lanza). Para no tener que
/// reproducirlo, se sustituyen solo los métodos de estado que deciden cosas (StateIdle, StateRoam,
/// StateAttack...) y la entrada del piloto se aplica antes, en el prefijo de Update.
/// </summary>
[HarmonyPatch(typeof(EnemyUpscream))]
internal static class UpscreamPatch
{
	/// <summary>Distancia máxima a la víctima para gritar. La IA original ataca a 1,5 m.</summary>
	public const float AlcanceAtaque = 2f;

	private const float DuracionAtaque = 1.5f;

	private const float MultiplicadorCorrer = 1.5f;

	private static bool _enAtaque;

	[HarmonyPrefix]
	[HarmonyPatch("Update")]
	private static void UpdatePrefix(EnemyUpscream __instance)
	{
		Enemy enemy = __instance.enemy;
		if (!Autoridad.Controla(enemy) || !SemiFunc.IsMasterClientOrSingleplayer())
		{
			return;
		}
		// Estados que no se interrumpen: el ataque, el aturdimiento y la aparición siguen su curso.
		// El Update original pasa a Stun por su cuenta si el enemigo está aturdido.
		if (enemy.IsStunned() || __instance.currentState is EnemyUpscream.State.Attack or EnemyUpscream.State.Stun or EnemyUpscream.State.Spawn)
		{
			return;
		}
		if (_enAtaque)
		{
			_enAtaque = false;
			Furia.FinDeSecuencia();
		}
		EntradaMonstruo entrada = Autoridad.Entrada;
		Controlar(__instance, enemy, entrada);
		Rotar(__instance, entrada);
	}

	private static void Controlar(EnemyUpscream upscream, Enemy enemy, EntradaMonstruo entrada)
	{
		if (entrada.Atacar && Furia.PuedeAtacar && !enemy.Jump.jumping)
		{
			PlayerAvatar? victima = VictimaDelante(enemy, entrada.MiradaPlana);
			if (victima != null)
			{
				EmpezarGrito(upscream, enemy, victima);
				return;
			}
		}
		EnemyNavMeshAgent navMeshAgent = enemy.NavMeshAgent;
		if (entrada.Direccion == Vector3.zero)
		{
			navMeshAgent.ResetPath();
			upscream.UpdateState(EnemyUpscream.State.Idle);
			return;
		}
		navMeshAgent.SetDestination(enemy.transform.position + entrada.Direccion * 3f);
		SemiFunc.EnemyCartJump(enemy);
		if (entrada.Correr)
		{
			navMeshAgent.OverrideAgent(navMeshAgent.DefaultSpeed * MultiplicadorCorrer, navMeshAgent.DefaultAcceleration, 0.2f);
		}
		upscream.UpdateState(EnemyUpscream.State.Roam);
	}

	/// <summary>
	/// El objetivo tiene que llegar a todos los clientes ANTES que el cambio de estado: el cliente de
	/// la víctima solo se bloquea si ve el estado Attack con su jugador como objetivo. Los dos RPC
	/// van por el mismo PhotonView, así que Photon los entrega en orden.
	/// </summary>
	private static void EmpezarGrito(EnemyUpscream upscream, Enemy enemy, PlayerAvatar victima)
	{
		_enAtaque = true;
		upscream.targetPlayer = victima;
		if (GameManager.Multiplayer())
		{
			upscream.photonView.RPC("TargetPlayerRPC", RpcTarget.All, victima.photonView.ViewID);
		}
		enemy.NavMeshAgent.ResetPath();
		SemiFunc.EnemyCartJumpReset(enemy);
		upscream.UpdateState(EnemyUpscream.State.Attack);
	}

	/// <summary>El jugador vivo más cercano dentro del alcance y no a la espalda del monstruo.</summary>
	private static PlayerAvatar? VictimaDelante(Enemy enemy, Vector3 mirada)
	{
		PlayerAvatar? resultado = null;
		float mejor = AlcanceAtaque;
		Vector3 origen = enemy.Rigidbody.transform.position;
		foreach (PlayerAvatar player in GameDirector.instance.PlayerList)
		{
			if (!player || player.isDisabled)
			{
				continue;
			}
			Vector3 hacia = player.transform.position - origen;
			float distancia = hacia.magnitude;
			hacia.y = 0f;
			// A menos de un metro cuenta aunque esté detrás: pegado al monstruo no hay forma de esquivarlo mirando.
			bool delante = mirada == Vector3.zero || distancia < 1f || Vector3.Dot(mirada.normalized, hacia.normalized) > 0.3f;
			if (delante && distancia < mejor)
			{
				mejor = distancia;
				resultado = player;
			}
		}
		return resultado;
	}

	private static void Rotar(EnemyUpscream upscream, EntradaMonstruo entrada)
	{
		Vector3 hacia = entrada.Direccion != Vector3.zero ? entrada.Direccion : entrada.MiradaPlana;
		hacia.y = 0f;
		if (hacia.sqrMagnitude > 0.0001f)
		{
			Quaternion objetivo = Quaternion.LookRotation(hacia);
			upscream.transform.rotation = Quaternion.Slerp(upscream.transform.rotation, objetivo, 8f * Time.deltaTime);
		}
	}

	// ---- Estados de la IA anulados mientras pilota un jugador ----

	[HarmonyPrefix]
	[HarmonyPatch("StateIdle")]
	private static bool StateIdlePrefix(EnemyUpscream __instance)
	{
		if (!Autoridad.Controla(__instance.enemy))
		{
			return true;
		}
		// Igual que la IA al entrar en Idle: dejar al agente donde está el cuerpo.
		if (__instance.stateImpulse)
		{
			__instance.stateImpulse = false;
			__instance.enemy.NavMeshAgent.Warp(__instance.enemy.Rigidbody.transform.position);
		}
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch("StateRoam")]
	private static bool StateRoamPrefix(EnemyUpscream __instance)
	{
		if (!Autoridad.Controla(__instance.enemy))
		{
			return true;
		}
		__instance.stateImpulse = false;
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch("IdleBreakLogic")]
	private static bool IdleBreakLogicPrefix(EnemyUpscream __instance)
	{
		return !Autoridad.Controla(__instance.enemy);
	}

	/// <summary>La IA gira según la velocidad del agente, muy despacio. Lo gira Rotar.</summary>
	[HarmonyPrefix]
	[HarmonyPatch("AgentVelocityRotation")]
	private static bool AgentVelocityRotationPrefix(EnemyUpscream __instance)
	{
		return !Autoridad.Controla(__instance.enemy);
	}

	/// <summary>
	/// Sustituye al ataque original, que al terminar elige al azar entre volver a Idle o marcharse
	/// del nivel (Leave). Aquí dura lo mismo, se mantiene encarado a la víctima y vuelve siempre a Idle.
	/// </summary>
	[HarmonyPrefix]
	[HarmonyPatch("StateAttack")]
	private static bool StateAttackPrefix(EnemyUpscream __instance)
	{
		Enemy enemy = __instance.enemy;
		if (!Autoridad.Controla(enemy))
		{
			return true;
		}
		if (__instance.stateImpulse)
		{
			__instance.stateImpulse = false;
			__instance.stateTimer = DuracionAtaque;
			enemy.NavMeshAgent.ResetPath();
			enemy.NavMeshAgent.Warp(enemy.Rigidbody.transform.position);
		}
		PlayerAvatar victima = __instance.targetPlayer;
		if (!victima || victima.isDisabled)
		{
			__instance.UpdateState(EnemyUpscream.State.Idle);
			return false;
		}
		Vector3 hacia = victima.transform.position - enemy.Rigidbody.transform.position;
		hacia.y = 0f;
		if (hacia.sqrMagnitude > 0.0001f)
		{
			__instance.transform.rotation = Quaternion.Slerp(__instance.transform.rotation, Quaternion.LookRotation(hacia), 20f * Time.deltaTime);
		}
		__instance.stateTimer -= Time.deltaTime;
		if (__instance.stateTimer <= 0f)
		{
			__instance.UpdateState(EnemyUpscream.State.Idle);
		}
		return false;
	}

	// ---- Percepciones ----

	[HarmonyPrefix]
	[HarmonyPatch("OnVision")]
	private static bool OnVisionPrefix(EnemyUpscream __instance)
	{
		return !Autoridad.EstaPoseido(__instance.enemy);
	}

	[HarmonyPrefix]
	[HarmonyPatch("OnInvestigate")]
	private static bool OnInvestigatePrefix(EnemyUpscream __instance)
	{
		return !Autoridad.EstaPoseido(__instance.enemy);
	}

	[HarmonyPrefix]
	[HarmonyPatch("OnGrabbed")]
	private static bool OnGrabbedPrefix(EnemyUpscream __instance)
	{
		return !Autoridad.EstaPoseido(__instance.enemy);
	}
}
