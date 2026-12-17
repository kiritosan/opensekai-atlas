using System;
using LitMotion;
using LitMotion.Extensions;
using Sekai.Live;
using UnityEngine;

namespace Sekai
{
	public class LifeView : MonoBehaviour
	{
		private const int MAX_LIFE_DIGITS = 10;

		/// <summary>With 双击暂停 on, how long after the first tap a second one still pauses, in real seconds.</summary>
		internal const float DOUBLE_TAP_WINDOW_SECONDS = 0.6f;

		/// <summary>How far the armed pause button fades before it comes back, as a share of its alpha.</summary>
		private const float ARMED_ALPHA = 0.35f;

		[UnityEngine.Serialization.FormerlySerializedAs("_lifeDefault")]
		[SerializeField]
		private Transform lifeDefault;

		[UnityEngine.Serialization.FormerlySerializedAs("_lifeDamage")]
		[SerializeField]
		private Transform lifeDamage;

		[UnityEngine.Serialization.FormerlySerializedAs("_lifeDefaultGauge")]
		[SerializeField]
		private SpriteRenderer lifeDefaultGauge;

		[UnityEngine.Serialization.FormerlySerializedAs("_lifeDamageGauge")]
		[SerializeField]
		private SpriteRenderer lifeDamageGauge;

		[UnityEngine.Serialization.FormerlySerializedAs("_number")]
		[SerializeField]
		private NumberView number;

		[UnityEngine.Serialization.FormerlySerializedAs("_outlineNumber")]
		[SerializeField]
		private NumberView outlineNumber;

		[UnityEngine.Serialization.FormerlySerializedAs("_pauseButton")]
		[SerializeField]
		private SpriteRenderer pauseButton;

		[UnityEngine.Serialization.FormerlySerializedAs("_pauseButtonDisable")]
		[SerializeField]
		private SpriteRenderer pauseButtonDisable;

		[UnityEngine.Serialization.FormerlySerializedAs("_skipButton")]
		[SerializeField]
		private SpriteRenderer skipButton;

		[UnityEngine.Serialization.FormerlySerializedAs("_pauseButtonController")]
		[SerializeField]
		private LiveSpriteButton pauseButtonController;

		[UnityEngine.Serialization.FormerlySerializedAs("_skipButtonController")]
		[SerializeField]
		private LiveSpriteButton skipButtonController;

		private int _maxLife;

		private Vector2 _lifeDefaultGaugeSize;

		private Vector2 _lifeDamageGaugeSize;

		private LiveBundleBuildData _liveBundleBuildData;

		private void Awake()
		{
			_liveBundleBuildData = ResourceCatalog.LiveBundleConfig.Load();
		}

		/// <param name="doubleTapToPause">
		/// The pause button pauses only on a second tap within <see cref="DOUBLE_TAP_WINDOW_SECONDS"/>
		/// (<c>LiveSettingData.DoubleTapToPause</c>); the first one makes it blink.
		/// </param>
		public void Setup(Action callback = null, int? initialLife = null, bool doubleTapToPause = false)
		{
			if (_liveBundleBuildData == null)
			{
				_liveBundleBuildData = ResourceCatalog.LiveBundleConfig.Load();
			}
			_maxLife = initialLife ?? (_liveBundleBuildData != null && _liveBundleBuildData.Life > 0 ? _liveBundleBuildData.Life : 1000);
			_lifeDefaultGaugeSize = lifeDefaultGauge != null ? lifeDefaultGauge.size : Vector2.one;
			_lifeDamageGaugeSize = lifeDamageGauge != null ? lifeDamageGauge.size : Vector2.one;
			if (number != null)
			{
				number.Setup("#ffffff", minimumDigits: MAX_LIFE_DIGITS);
			}
			if (outlineNumber != null)
			{
				outlineNumber.Setup("#ffffff", minimumDigits: MAX_LIFE_DIGITS);
			}
			SetupButton(callback, doubleTapToPause);
			Clear();
		}

		private void SetupButton(Action callback, bool doubleTapToPause)
		{
			_pauseEnabled = callback != null;
			_onPause = callback;
			_doubleTapToPause = doubleTapToPause;
			_onSkip = null;
			Disarm();
			ShowPauseButton();
			if (_pauseEnabled && pauseButtonController != null)
			{
				pauseButtonController.Setup(PressPause);
			}
			if (skipButtonController != null)
			{
				skipButtonController.Setup(PressSkip);
			}
		}

		public void CalculateButtonBounds(Camera camera)
		{
			_buttonCamera = camera;
			if (pauseButtonController != null)
			{
				pauseButtonController.CalculateBounds(camera);
			}
			if (skipButtonController != null && skipButton != null && skipButton.gameObject.activeInHierarchy)
			{
				skipButtonController.CalculateBounds(camera);
			}
		}

		private bool _pauseEnabled;
		private Action _onPause;
		private bool _doubleTapToPause;
		// Real time until which a second tap pauses; the first tap of a double tap sets it.
		private float _armedUntil = float.NegativeInfinity;
		private MotionHandle _armedMotion;
		private float _pauseButtonAlpha = 1f;
		private Action _onSkip;
		private Camera _buttonCamera;

		/// <summary>Whether a first tap is waiting for the second that pauses.</summary>
		internal bool IsPauseArmed => Time.unscaledTime <= _armedUntil;

		/// <summary>
		/// A tap on the pause button. With 双击暂停 the first tap only arms it: the button fades and comes back
		/// over the window, and a second tap inside it pauses.
		/// </summary>
		internal void PressPause()
		{
			if (!_doubleTapToPause || IsPauseArmed)
			{
				Disarm();
				_onPause?.Invoke();
				return;
			}

			_armedUntil = Time.unscaledTime + DOUBLE_TAP_WINDOW_SECONDS;
			BlinkPauseButton();
		}

		private void BlinkPauseButton()
		{
			if (pauseButton == null)
			{
				return;
			}

			_armedMotion.TryCancel();
			_pauseButtonAlpha = pauseButton.color.a;
			// Down and back up once, so the button is whole again when the window closes.
			_armedMotion = LMotion.Create(_pauseButtonAlpha, _pauseButtonAlpha * ARMED_ALPHA, DOUBLE_TAP_WINDOW_SECONDS * 0.5f)
				.WithEase(Ease.OutQuad)
				.WithLoops(2, LoopType.Yoyo)
				.WithScheduler(LiveMotion.Scheduler(unscaled: true))
				.BindToColorA(pauseButton);
		}

		private void Disarm()
		{
			_armedUntil = float.NegativeInfinity;
			if (_armedMotion.TryCancel() && pauseButton != null)
			{
				Color color = pauseButton.color;
				color.a = _pauseButtonAlpha;
				pauseButton.color = color;
			}
			_armedMotion = default;
		}

		private void OnDisable()
		{
			Disarm();
		}

		public bool IsSkipShown => _onSkip != null;

		/// <summary>
		/// Puts the skip button where the pause button is, until it is pressed or <see cref="HideSkip"/>.
		/// The two share a spot and an outline, so only one is ever on screen.
		/// </summary>
		public void ShowSkip(Action onSkip)
		{
			if (onSkip == null || skipButton == null)
			{
				return;
			}

			_onSkip = onSkip;
			Disarm();
			SetActive(pauseButton, false);
			SetActive(pauseButtonDisable, false);
			SetActive(skipButton, true);
			// The bounds of a renderer that was switched off are empty, so they are taken now.
			if (skipButtonController != null && _buttonCamera != null)
			{
				skipButtonController.CalculateBounds(_buttonCamera);
			}
		}

		/// <summary>Puts the pause button back.</summary>
		public void HideSkip()
		{
			_onSkip = null;
			ShowPauseButton();
		}

		private void ShowPauseButton()
		{
			SetActive(skipButton, false);
			SetActive(pauseButton, _pauseEnabled);
			SetActive(pauseButtonDisable, !_pauseEnabled);
		}

		private void PressSkip()
		{
			Action callback = _onSkip;
			HideSkip();
			callback?.Invoke();
		}

		public void Clear()
		{
			if (lifeDefault != null)
			{
				lifeDefault.localScale = Vector3.one;
			}
			if (lifeDamage != null)
			{
				lifeDamage.localScale = Vector3.zero;
			}
			if (lifeDefaultGauge != null)
			{
				lifeDefaultGauge.size = _lifeDefaultGaugeSize;
			}
			if (lifeDamageGauge != null)
			{
				lifeDamageGauge.size = _lifeDamageGaugeSize;
			}
			if (number != null)
			{
				number.UpdateNumber(_maxLife);
			}
			if (outlineNumber != null)
			{
				outlineNumber.UpdateNumber(_maxLife);
			}
		}

		public void Excute(int life)
		{
			float rate = _maxLife <= 0 ? 0f : Mathf.Clamp01((float)life / _maxLife);
			bool isDefault = rate > 0.2f;
			if (lifeDefault != null)
			{
				lifeDefault.localScale = isDefault ? Vector3.one : Vector3.zero;
			}
			if (lifeDamage != null)
			{
				lifeDamage.localScale = isDefault ? Vector3.zero : Vector3.one;
			}
			if (lifeDefaultGauge != null)
			{
				lifeDefaultGauge.size = new Vector2(_lifeDefaultGaugeSize.x * rate, _lifeDefaultGaugeSize.y);
			}
			if (lifeDamageGauge != null)
			{
				lifeDamageGauge.size = new Vector2(_lifeDamageGaugeSize.x * rate, _lifeDamageGaugeSize.y);
			}
			if (number != null)
			{
				number.UpdateNumber(life);
			}
			if (outlineNumber != null)
			{
				outlineNumber.UpdateNumber(life);
			}
		}

		public LifeView()
		{
		}

		private static void SetActive(SpriteRenderer renderer, bool active)
		{
			if (renderer != null)
			{
				renderer.gameObject.SetActive(active);
			}
		}
	}
}
