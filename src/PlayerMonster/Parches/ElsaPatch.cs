using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace JugadorMonstruo.Parches;

/// <summary>
/// Elsa (EnemyElsa): perrita inofensiva que, enfadada, se transforma en una bestia que persigue y hace daño.
///
/// En pequeña el botón de ataque ladra, y cada ladrido con humanos cerca sube la ira (ver IraElsa).
/// Con la ira llena, el ataque la transforma si hay sitio. En grande persigue con la animación original
/// de caza (la que hace daño) y la ira se va gastando; al vaciarse, vuelve a ser pequeña.
///
/// Los estados de "mantenimiento" del juego (aparecer, aturdida, acariciada, rescate al caer a un foso,
/// las dos transformaciones) se ejecutan tal cual. Los de decidir (pasear, investigar, perseguir...) los
/// sustituye la entrada del piloto.
/// </summary>
[HarmonyPatch(typeof(EnemyElsa))]
internal static class ElsaPatch
{
	private const float VelocidadCorrerPequena = 3f;

	private const float VelocidadGrande = 4f;

	private const float VelocidadCorrerGrande = 5.5f;

	// Fuera del navmesh (bajo camas, mesas, sofás) se mueve "gateando", más despacio.
	private const float VelocidadLibre = 1.5f;

	private const float VelocidadLibreCorriendo = 2.5f;

	/// <summary>true mientras Elsa pequeña se mueve sin agente de navegación (ver MoverLibre).</summary>
	private static bool _libre;

	[HarmonyPrefix]
	[HarmonyPatch("Update")]
	private static bool UpdatePrefix(EnemyElsa __instance)
	{
		Enemy enemy = __instance.enemy;
		if (!Autoridad.Controla(enemy))
		{
			return true;
		}
		// Lo que el Update original hace en todos los clientes antes de la parte del anfitrión.
		__instance.HeadRotationLogic();
		__instance.TailSpringLogic();
		__instance.EarSpringLogic();
		__instance.BarkLogic();
		__instance.HeadWiggle();
		__instance.EyeEmissionLogic();
		__instance.DuckBucketCheck();
		__instance.OverrideOvercharge();
		if (!LevelGenerator.Instance.Generated)
		{
			return false;
		}
		// El enfado del juego se sincroniza solo con todos los clientes y mueve ojos, temblor y tono del
		// ladrido. Atado a nuestra barra, los humanos ven cuándo toca acariciarla.
		__instance.angryTimer = IraElsa.Nivel * __instance.angryTimerMax;

		if (enemy.IsStunned())
		{
			if (__instance.IsBig())
			{
				IraElsa.Reiniciar();
				__instance.UpdateState(EnemyElsa.State.TransformBigToSmall);
			}
			else
			{
				__instance.UpdateState(EnemyElsa.State.StunSmall);
			}
		}
		else if (enemy.CurrentState == EnemyState.Despawn && !__instance.IsBig())
		{
			__instance.UpdateState(EnemyElsa.State.DespawnSmall);
		}

		__instance.GravityLogic();
		__instance.FlyBackConditionLogic();
		__instance.BackToNavmeshPosition();
		__instance.DuckBucketLogic();

		EntradaMonstruo entrada = Autoridad.Entrada;
		bool pilotada = EsEstadoPilotado(__instance.currentState);
		if (!pilotada)
		{
			// En los estados originales (caricia, aturdida, transformación...) gira como en el juego.
			__instance.RotationLogic();
		}
		switch (__instance.currentState)
		{
		// Estados que siguen su curso original.
		case EnemyElsa.State.SpawnSmall:
			__instance.StateSpawnSmall();
			break;
		case EnemyElsa.State.PetSmall:
			__instance.StatePetSmall();
			break;
		case EnemyElsa.State.StunSmall:
			__instance.StateStunSmall();
			break;
		case EnemyElsa.State.BackToNavMeshSmall:
			__instance.StateBackToNavMeshSmall();
			break;
		case EnemyElsa.State.FlyBackUpSmall:
			__instance.StateFlyBackUpSmall();
			break;
		case EnemyElsa.State.FlyBackToNavMeshSmall:
			__instance.StateFlyBackToNavMeshSmall();
			break;
		case EnemyElsa.State.FlyBackStopSmall:
			__instance.StateFlyBackStopSmall();
			break;
		case EnemyElsa.State.DespawnSmall:
			__instance.StateDespawnSmall();
			break;
		case EnemyElsa.State.TransformSmallToBig:
			__instance.StateTransformSmallToBig();
			break;
		case EnemyElsa.State.TransformBigToSmall:
			__instance.StateTransformBigToSmall();
			break;

		// Forma grande: cualquier estado de caza pasa a GoToPlayerBig, que es el que lleva la animación
		// de persecución. Los demás (subirse encima, mirar bajo los muebles) necesitan un objetivo.
		case EnemyElsa.State.GoToPlayerBig:
		case EnemyElsa.State.GoToPlayerOverBig:
		case EnemyElsa.State.BackToNavMeshBig:
		case EnemyElsa.State.LookUnderStartBig:
		case EnemyElsa.State.LookUnderBig:
		case EnemyElsa.State.LookUnderStopBig:
			ControlarGrande(__instance, enemy, entrada);
			break;

		default:
			ControlarPequena(__instance, enemy, entrada);
			break;
		}
		if (pilotada)
		{
			Rotar(__instance, entrada);
		}
		return false;
	}

	/// <summary>Estados en los que manda el piloto (los que no ejecutan su método original).</summary>
	private static bool EsEstadoPilotado(EnemyElsa.State estado)
	{
		return estado is not (EnemyElsa.State.SpawnSmall or EnemyElsa.State.PetSmall or EnemyElsa.State.StunSmall
			or EnemyElsa.State.BackToNavMeshSmall or EnemyElsa.State.FlyBackUpSmall or EnemyElsa.State.FlyBackToNavMeshSmall
			or EnemyElsa.State.FlyBackStopSmall or EnemyElsa.State.DespawnSmall
			or EnemyElsa.State.TransformSmallToBig or EnemyElsa.State.TransformBigToSmall);
	}

	/// <summary>
	/// Mira hacia donde pulsa el piloto. La rotación original (FollowControllerRotation) sigue la velocidad
	/// del cuerpo, así que al rozar una pared o subir un escalón la desviaba y la hacía girar sola.
	/// Quieta, conserva la última orientación.
	/// </summary>
	private static void Rotar(EnemyElsa elsa, EntradaMonstruo entrada)
	{
		Vector3 hacia = entrada.Direccion;
		hacia.y = 0f;
		if (hacia.sqrMagnitude > 0.0001f)
		{
			elsa.rotationTarget = Quaternion.LookRotation(hacia);
		}
		elsa.transform.rotation = SemiFunc.SpringQuaternionGet(elsa.rotationSpring, elsa.rotationTarget);
	}

	private static void ControlarPequena(EnemyElsa elsa, Enemy enemy, EntradaMonstruo entrada)
	{
		if (entrada.Atacar && Furia.PuedeAtacar)
		{
			if (IraElsa.Llena && !enemy.Jump.jumping && CabeGrande(elsa, enemy))
			{
				Plugin.Log.LogInfo("Elsa: transformación.");
				elsa.UpdateState(EnemyElsa.State.TransformSmallToBig);
				return;
			}
			Ladrar(elsa, enemy);
		}
		Mover(elsa, enemy, entrada, entrada.Correr ? VelocidadCorrerPequena : 0f, EnemyElsa.State.RoamSmall, EnemyElsa.State.IdleSmall);
	}

	private static void ControlarGrande(EnemyElsa elsa, Enemy enemy, EntradaMonstruo entrada)
	{
		_libre = false; // la forma grande no cabe bajo los muebles: siempre con agente
		if (elsa.currentState != EnemyElsa.State.GoToPlayerBig)
		{
			elsa.UpdateState(EnemyElsa.State.GoToPlayerBig);
		}
		if (elsa.stateImpulse)
		{
			elsa.stateImpulse = false;
			elsa.RigidbodyReset();
		}
		if (IraElsa.GastarEnGrande(Time.deltaTime))
		{
			Plugin.Log.LogInfo("Elsa: se le ha pasado el enfado, vuelve a ser pequeña.");
			elsa.UpdateState(EnemyElsa.State.TransformBigToSmall);
			return;
		}
		// En grande el ataque es el contacto; el botón solo ladra (sin efecto en la barra).
		if (entrada.Atacar && Furia.PuedeAtacar)
		{
			Furia.FinDeSecuencia();
			elsa.Bark();
		}
		elsa.BigOverrides();
		EnemyNavMeshAgent agente = enemy.NavMeshAgent;
		if (entrada.Direccion == Vector3.zero)
		{
			agente.ResetPath();
			return;
		}
		agente.SetDestination(enemy.transform.position + entrada.Direccion * 3f);
		agente.OverrideAgent(entrada.Correr ? VelocidadCorrerGrande : VelocidadGrande, 999f, 0.2f);
	}

	private static void Ladrar(EnemyElsa elsa, Enemy enemy)
	{
		Furia.FinDeSecuencia(); // recarga corta: un ladrido por segundo como mucho
		elsa.Bark();
		bool cerca = Presencia.HayHumanoCerca(enemy);
		IraElsa.Ladrido(cerca);
	}

	private static void Mover(EnemyElsa elsa, Enemy enemy, EntradaMonstruo entrada, float velocidad, EnemyElsa.State andando, EnemyElsa.State quieta)
	{
		EnemyNavMeshAgent agente = enemy.NavMeshAgent;
		if (entrada.Direccion == Vector3.zero)
		{
			if (_libre)
			{
				// Quieta bajo un mueble: el agente sigue apagado para que no la saque de ahí.
				enemy.NavMeshAgent.Disable(0.1f);
				elsa.transform.position = enemy.Rigidbody.transform.position;
			}
			else if (elsa.currentState != quieta)
			{
				elsa.AgentReset();
			}
			elsa.UpdateState(quieta);
			elsa.stateImpulse = false;
			return;
		}
		elsa.UpdateState(andando);
		elsa.stateImpulse = false;
		if (HaceFaltaMoverLibre(enemy, entrada.Direccion))
		{
			MoverLibre(elsa, enemy, entrada);
			return;
		}
		if (_libre)
		{
			// De vuelta en terreno navegable: el agente reaparece donde está el cuerpo.
			_libre = false;
			elsa.AgentReset();
		}
		agente.SetDestination(enemy.transform.position + entrada.Direccion * 3f);
		SemiFunc.EnemyCartJump(enemy);
		if (velocidad > 0f)
		{
			elsa.OverrideMoveSpeed(velocidad);
		}
	}

	/// <summary>
	/// El navmesh no llega bajo los muebles: está calculado para la altura de los enemigos. Pero que no
	/// haya navmesh delante no basta: tampoco lo hay contra una pared o al borde de un escalón, y ahí
	/// soltar la navegación la dejaba empujando contra la pared. Solo se mueve libre si:
	/// - ya está fuera del navmesh (debajo de algo), para poder seguir y salir; o
	/// - delante no hay navmesh, hay algo encima a poca altura (el mueble) y no hay pared a su altura.
	/// </summary>
	private static bool HaceFaltaMoverLibre(Enemy enemy, Vector3 direccion)
	{
		Vector3 cuerpo = enemy.Rigidbody.transform.position;
		if (!NavMesh.SamplePosition(cuerpo, out _, 1f, NavMesh.AllAreas))
		{
			return true;
		}
		Vector3 delante = cuerpo + direccion * 0.6f;
		if (NavMesh.SamplePosition(delante, out _, 0.5f, NavMesh.AllAreas))
		{
			return false;
		}
		int suelo = LayerMask.GetMask("Default");
		bool muebleEncima = Physics.Raycast(delante + Vector3.up * 0.1f, Vector3.up, 1.2f, suelo, QueryTriggerInteraction.Ignore);
		bool pared = Physics.Raycast(cuerpo + Vector3.up * 0.15f, direccion, 0.6f, suelo, QueryTriggerInteraction.Ignore);
		return muebleEncima && !pared;
	}

	/// <summary>
	/// Lo mismo que hace la IA para perseguir a un jugador agachado bajo un mueble (GoToPlayerUnderSmall):
	/// se apaga el agente y se empuja a mano el punto que sigue el cuerpo. Son las colisiones del cuerpo
	/// pequeño las que deciden si cabe. El punto se ata al cuerpo para que no se aleje si choca con algo.
	/// </summary>
	private static void MoverLibre(EnemyElsa elsa, Enemy enemy, EntradaMonstruo entrada)
	{
		_libre = true;
		enemy.NavMeshAgent.Disable(0.1f);
		Vector3 cuerpo = enemy.Rigidbody.transform.position;
		if (Vector3.Distance(elsa.transform.position, cuerpo) > 0.5f)
		{
			elsa.transform.position = cuerpo;
		}
		float velocidad = entrada.Correr ? VelocidadLibreCorriendo : VelocidadLibre;
		elsa.transform.position += entrada.Direccion * velocidad * Time.deltaTime;
	}

	/// <summary>
	/// ¿Cabe la forma grande aquí? La misma prueba que hace la IA antes de transformarse: activar un
	/// momento el colisionador grande y mirar si choca con algo.
	/// </summary>
	private static bool CabeGrande(EnemyElsa elsa, Enemy enemy)
	{
		Vector3 posicion = enemy.Rigidbody.transform.position;
		elsa.bigColliderTransform.gameObject.SetActive(true);
		bool choca = SemiFunc.EnemyPhysObjectBoundingBoxCheck(posicion, posicion + new Vector3(0f, 0.1f, 0f), enemy.Rigidbody.rb, _checkDefault: true, 1f);
		elsa.bigColliderTransform.gameObject.SetActive(false);
		if (choca)
		{
			Plugin.Log.LogInfo("Elsa: no hay sitio para transformarse aquí.");
		}
		return !choca;
	}

	/// <summary>
	/// Una caricia. El OnGrabbed original se deja tal cual: suelta al jugador, la deja quieta un segundo
	/// (PetSmall) y lanza este RPC con las partículas. Aquí solo se descuenta la ira.
	/// </summary>
	[HarmonyPostfix]
	[HarmonyPatch("PetRPC")]
	private static void PetRPCPostfix(EnemyElsa __instance)
	{
		if (!SemiFunc.IsMasterClientOrSingleplayer() || !Autoridad.EstaPoseido(__instance.enemy))
		{
			return;
		}
		if (!__instance.IsBig() && !__instance.IsTransforming())
		{
			IraElsa.Caricia();
		}
	}

	[HarmonyPrefix]
	[HarmonyPatch("OnVision")]
	private static bool OnVisionPrefix(EnemyElsa __instance)
	{
		return !Autoridad.EstaPoseido(__instance.enemy);
	}

	[HarmonyPrefix]
	[HarmonyPatch("OnInvestigate")]
	private static bool OnInvestigatePrefix(EnemyElsa __instance)
	{
		return !Autoridad.EstaPoseido(__instance.enemy);
	}
}
