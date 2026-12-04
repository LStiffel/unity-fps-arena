using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using MyFPS.Weapons;

namespace MyFPS.UI
{
    /// <summary>
    /// Game HUD, built entirely at runtime on its own overlay canvas (no prefab or sprite needed):
    ///   - top: enemies remaining, with a punch / shake / red flash / floating "-1" on every kill
    ///   - bottom right: ammo, punches on each shot, turns orange when low, shows reload state
    ///   - top left: run timer and the level's best time; turns orange once the run is slower than the record
    ///   - centre: 3-2-1-GO countdown, then the victory message with the clear time and how it compares to
    ///     the record (stays until the level restarts)
    /// GameFlowManager creates it and drives the enemy counter, timer, countdown and victory; ammo is self-driven
    /// from the player's WeaponController.
    /// </summary>
    public class GameHUD : MonoBehaviour
    {
        [Header("Colors")]
        [SerializeField] private Color _textColor = Color.white;
        [SerializeField] private Color _dimColor = new Color(1f, 1f, 1f, 0.6f);
        [SerializeField] private Color _killFlashColor = new Color(1f, 0.25f, 0.2f);
        [SerializeField] private Color _goldColor = new Color(1f, 0.78f, 0.22f);
        [SerializeField] private Color _lowAmmoColor = new Color(1f, 0.45f, 0.15f);
        [SerializeField] private Color _goColor = new Color(0.4f, 1f, 0.5f);
        [SerializeField] private Color _behindRecordColor = new Color(1f, 0.45f, 0.15f);
        [SerializeField] private Color _timerFailedColor = new Color(1f, 0.3f, 0.25f, 0.7f);
        [SerializeField] private Color _invincibleColor = new Color(0.55f, 0.8f, 1f);

        [Header("Enemy Counter Juice")]
        [SerializeField] private float _killPunchScale = 1.7f;
        [SerializeField] private float _killAnimDuration = 0.45f;
        [SerializeField] private float _killShake = 14f;        // pixels
        [SerializeField] private float _floatDistance = 70f;    // how far the "-1" drifts down from the counter
        [SerializeField] private float _floatDuration = 0.7f;

        [Header("Ammo")]
        [SerializeField, Range(0f, 1f)] private float _lowAmmoFraction = 0.3f;
        [SerializeField] private float _firePunchScale = 1.15f;
        [SerializeField] private float _firePunchDuration = 0.1f;

        [Header("Countdown")]
        [SerializeField] private float _countdownPopScale = 2.4f;
        [SerializeField] private float _countdownPopDuration = 0.25f;
        [SerializeField] private float _goHold = 0.6f;
        [SerializeField] private float _goFade = 0.35f;

        // Enemy counter
        private RectTransform _enemyRoot;
        private Vector2 _enemyRootPos;
        private TextMeshProUGUI _enemyCount;
        private TextMeshProUGUI _enemyLabel;
        private float _killTimer = -1f;
        private Color _enemyBaseColor;

        // Ammo
        private WeaponController _weapon;
        private RectTransform _ammoCountRect;
        private TextMeshProUGUI _ammoCount;
        private TextMeshProUGUI _ammoMax;
        private TextMeshProUGUI _ammoHint;
        private float _fireTimer = -1f;
        private bool _reloading;

        // Run timer
        private RectTransform _timerRoot;
        private TextMeshProUGUI _timerText;
        private TextMeshProUGUI _bestText;
        private float? _bestTime;
        private bool _timerFailed;
        private float _timerPunch = -1f;

        // Countdown
        private TextMeshProUGUI _countdown;
        private float _countdownTimer = -1f;
        private bool _countdownIsGo;

        // Victory
        private RectTransform _victoryRoot;
        private TextMeshProUGUI _victoryTitle;
        private TextMeshProUGUI _victorySub;
        private TextMeshProUGUI _victoryTime;
        private TextMeshProUGUI _victoryResult;
        private bool _victoryRecord;
        private float _victoryTimer = -1f;

        private RectTransform _canvasRect;

        #region Build

        private void Awake()
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            _canvasRect = (RectTransform)transform;

            BuildEnemyCounter();
            BuildAmmo();
            BuildTimer();
            BuildCountdown();
            BuildVictory();
        }

        private void BuildEnemyCounter()
        {
            _enemyRoot = NewRect("EnemyCounter", _canvasRect, new Vector2(0.5f, 1f), new Vector2(0f, -40f), new Vector2(400f, 130f));
            _enemyRootPos = _enemyRoot.anchoredPosition;

            _enemyCount = NewText("Count", _enemyRoot, 84f, TextAlignmentOptions.Center, FontStyles.Bold);
            Place(_enemyCount.rectTransform, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(400f, 90f));

            _enemyLabel = NewText("Label", _enemyRoot, 22f, TextAlignmentOptions.Center, FontStyles.Bold);
            Place(_enemyLabel.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -88f), new Vector2(400f, 30f));
            _enemyLabel.characterSpacing = 12f;
            _enemyLabel.color = _dimColor;
            _enemyLabel.text = "ENEMIES LEFT";

            _enemyBaseColor = _textColor;
            _enemyRoot.gameObject.SetActive(false); // shown once GameFlowManager sets the count
        }

        private void BuildAmmo()
        {
            RectTransform root = NewRect("Ammo", _canvasRect, new Vector2(1f, 0f), new Vector2(-60f, 50f), new Vector2(360f, 130f));
            root.pivot = new Vector2(1f, 0f);

            _ammoCount = NewText("Count", root, 76f, TextAlignmentOptions.BottomRight, FontStyles.Bold);
            _ammoCountRect = _ammoCount.rectTransform;
            _ammoCountRect.anchorMin = _ammoCountRect.anchorMax = new Vector2(1f, 0f);
            _ammoCountRect.pivot = new Vector2(1f, 0f);
            _ammoCountRect.anchoredPosition = new Vector2(-110f, 22f);
            _ammoCountRect.sizeDelta = new Vector2(220f, 90f);

            _ammoMax = NewText("Max", root, 34f, TextAlignmentOptions.BottomLeft, FontStyles.Bold);
            RectTransform maxRect = _ammoMax.rectTransform;
            maxRect.anchorMin = maxRect.anchorMax = new Vector2(1f, 0f);
            maxRect.pivot = new Vector2(1f, 0f);
            maxRect.anchoredPosition = new Vector2(0f, 32f);
            maxRect.sizeDelta = new Vector2(105f, 50f);
            _ammoMax.color = _dimColor;

            _ammoHint = NewText("Hint", root, 20f, TextAlignmentOptions.BottomRight, FontStyles.Bold);
            RectTransform hintRect = _ammoHint.rectTransform;
            hintRect.anchorMin = hintRect.anchorMax = new Vector2(1f, 0f);
            hintRect.pivot = new Vector2(1f, 0f);
            hintRect.anchoredPosition = Vector2.zero;
            hintRect.sizeDelta = new Vector2(360f, 28f);
            _ammoHint.characterSpacing = 8f;
            _ammoHint.text = "";

            root.gameObject.SetActive(false); // shown once a weapon is found
        }

        private void BuildTimer()
        {
            _timerRoot = NewRect("Timer", _canvasRect, new Vector2(0f, 1f), new Vector2(60f, -40f), new Vector2(420f, 140f));

            TextMeshProUGUI label = NewText("Label", _timerRoot, 22f, TextAlignmentOptions.Left, FontStyles.Bold);
            Place(label.rectTransform, new Vector2(0f, 1f), Vector2.zero, new Vector2(420f, 30f));
            label.characterSpacing = 12f;
            label.color = _dimColor;
            label.text = "TIME";

            _timerText = NewText("Time", _timerRoot, 64f, TextAlignmentOptions.Left, FontStyles.Bold);
            Place(_timerText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, -28f), new Vector2(420f, 72f));
            _timerText.rectTransform.pivot = new Vector2(0f, 0.5f); // punch from the left edge, not the corner
            _timerText.rectTransform.anchoredPosition = new Vector2(0f, -64f);

            _bestText = NewText("Best", _timerRoot, 26f, TextAlignmentOptions.Left, FontStyles.Bold);
            Place(_bestText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, -104f), new Vector2(420f, 34f));
            _bestText.color = _dimColor;

            _timerRoot.gameObject.SetActive(false); // shown once GameFlowManager starts the level
        }

        private void BuildCountdown()
        {
            _countdown = NewText("Countdown", _canvasRect, 220f, TextAlignmentOptions.Center, FontStyles.Bold);
            Place(_countdown.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 60f), new Vector2(900f, 300f));
            _countdown.outlineWidth = 0.18f;
            _countdown.gameObject.SetActive(false);
        }

        private void BuildVictory()
        {
            _victoryRoot = NewRect("Victory", _canvasRect, new Vector2(0.5f, 0.5f), new Vector2(0f, 140f), new Vector2(1400f, 260f));

            _victoryTitle = NewText("Title", _victoryRoot, 130f, TextAlignmentOptions.Center, FontStyles.Bold);
            Place(_victoryTitle.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 40f), new Vector2(1400f, 160f));
            _victoryTitle.color = _goldColor;
            _victoryTitle.outlineWidth = 0.2f;
            _victoryTitle.text = "WELL PLAYED!";

            _victoryTime = NewText("Time", _victoryRoot, 72f, TextAlignmentOptions.Center, FontStyles.Bold);
            Place(_victoryTime.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, -65f), new Vector2(1400f, 90f));
            _victoryTime.text = "";

            _victoryResult = NewText("Result", _victoryRoot, 40f, TextAlignmentOptions.Center, FontStyles.Bold);
            Place(_victoryResult.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, -130f), new Vector2(1400f, 56f));
            _victoryResult.characterSpacing = 4f;
            _victoryResult.text = "";

            _victorySub = NewText("Subtitle", _victoryRoot, 38f, TextAlignmentOptions.Center, FontStyles.Bold);
            Place(_victorySub.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, -200f), new Vector2(1400f, 60f));
            _victorySub.text = "Shoot the <color=#FFC738>golden cube</color> to restart";

            _victoryRoot.gameObject.SetActive(false);
        }

        #endregion

        #region Public API — called by GameFlowManager

        public void SetEnemyCount(int remaining, int total)
        {
            _enemyRoot.gameObject.SetActive(total > 0);
            _enemyCount.text = FormatEnemies(remaining, total);
            _enemyCount.color = _enemyBaseColor;
        }

        public void OnEnemyKilled(int remaining, int total)
        {
            _enemyRoot.gameObject.SetActive(true);
            _enemyCount.text = FormatEnemies(remaining, total);
            if (remaining == 0) _enemyBaseColor = _goldColor; // counter turns gold on the last kill
            _killTimer = 0f;
            StartCoroutine(FloatingMinusOne());
        }

        /// <summary>Shows one countdown step ("3", "2", "1"...). With isGo it fades out on its own.</summary>
        public void ShowCountdown(string text, bool isGo)
        {
            _countdown.gameObject.SetActive(true);
            _countdown.text = text;
            _countdown.color = isGo ? _goColor : _textColor;
            _countdownIsGo = isGo;
            _countdownTimer = 0f;
        }

        /// <summary>Shows the timer at 0 with the level's best time (null if never cleared).</summary>
        public void ShowTimer(float? bestTime, bool invincible)
        {
            _bestTime = bestTime;
            _timerFailed = false;
            _timerRoot.gameObject.SetActive(true);
            SetTimer(0f);

            if (invincible) { _bestText.text = "INVINCIBLE · NOT RANKED"; _bestText.color = _invincibleColor; }
            else if (bestTime.HasValue) { _bestText.text = "BEST  " + Mono(Game.BestTimes.Format(bestTime.Value)); _bestText.color = _dimColor; }
            else { _bestText.text = "NO RECORD YET"; _bestText.color = _dimColor; }
        }

        public void SetTimer(float seconds)
        {
            _timerText.text = Mono(Game.BestTimes.Format(seconds));
            if (_timerFailed) return;
            bool behind = _bestTime.HasValue && seconds > _bestTime.Value;
            _timerText.color = behind ? _behindRecordColor : _textColor;
        }

        /// <summary>Freezes the timer: punches on a clear, dims to red when the player died.</summary>
        public void StopTimer(bool failed)
        {
            _timerFailed = failed;
            if (failed) _timerText.color = _timerFailedColor;
            else _timerPunch = 0f;
        }

        /// <summary>Victory without a time (the level was cleared before the clock started).</summary>
        public void ShowVictory() => ShowVictory(null, null, false, false);

        /// <summary>Victory with the clear time and how it compares to the best time before this run.</summary>
        public void ShowVictory(float? time, float? previousBest, bool newRecord, bool invincible)
        {
            _countdown.gameObject.SetActive(false);
            _victoryRoot.gameObject.SetActive(true);
            _victoryTimer = 0f;
            _victoryRecord = newRecord;

            if (!time.HasValue)
            {
                _victoryTime.text = "";
                _victoryResult.text = "";
                return;
            }

            string clear = Game.BestTimes.Format(time.Value);
            _victoryTime.text = Mono(clear);

            if (invincible)
            {
                _victoryResult.text = "Invincible run · not recorded";
                _victoryResult.color = _invincibleColor;
            }
            else if (newRecord)
            {
                _victoryResult.text = previousBest.HasValue
                    ? $"NEW RECORD!  <size=80%>-{Game.BestTimes.Format(previousBest.Value - time.Value)}</size>"
                    : "NEW RECORD!";
                _victoryResult.color = _goldColor;
                _timerText.color = _goldColor;
                _bestText.text = "BEST  " + Mono(clear);
                _bestText.color = _goldColor;
            }
            else
            {
                float gap = time.Value - previousBest.GetValueOrDefault();
                _victoryResult.text = $"+{Game.BestTimes.Format(gap)} behind your best ({Game.BestTimes.Format(previousBest.GetValueOrDefault())})";
                _victoryResult.color = _behindRecordColor;
            }
        }

        #endregion

        #region Ammo

        private void Start()
        {
            _weapon = FindAnyObjectByType<WeaponController>();
            if (_weapon == null) return;

            _weapon.OnAmmoChanged += HandleAmmoChanged;
            _weapon.OnFired += HandleFired;
            _weapon.OnReloadStart += HandleReloadStart;
            _weapon.OnReloadEnd += HandleReloadEnd;
            _ammoCount.transform.parent.gameObject.SetActive(true);
            HandleAmmoChanged(_weapon.CurrentAmmo, _weapon.MagazineSize);
        }

        private void OnDestroy()
        {
            if (_weapon == null) return;
            _weapon.OnAmmoChanged -= HandleAmmoChanged;
            _weapon.OnFired -= HandleFired;
            _weapon.OnReloadStart -= HandleReloadStart;
            _weapon.OnReloadEnd -= HandleReloadEnd;
        }

        private void HandleAmmoChanged(int current, int max)
        {
            _ammoCount.text = current.ToString();
            _ammoMax.text = "/ " + max;
            RefreshAmmoState(current, max);
        }

        private void HandleFired() => _fireTimer = 0f;

        private void HandleReloadStart()
        {
            _reloading = true;
            RefreshAmmoState(_weapon.CurrentAmmo, _weapon.MagazineSize);
        }

        private void HandleReloadEnd()
        {
            _reloading = false;
            RefreshAmmoState(_weapon.CurrentAmmo, _weapon.MagazineSize);
        }

        private void RefreshAmmoState(int current, int max)
        {
            bool low = max > 0 && current <= Mathf.CeilToInt(max * _lowAmmoFraction);
            _ammoCount.color = low && !_reloading ? _lowAmmoColor : _textColor;

            if (_reloading) { _ammoHint.text = "RELOADING..."; _ammoHint.color = _dimColor; }
            else if (current == 0) { _ammoHint.text = "RELOAD [R]"; _ammoHint.color = _lowAmmoColor; }
            else _ammoHint.text = "";
        }

        #endregion

        #region Animation

        private void Update()
        {
            // Unscaled so the HUD keeps animating during hit-stop / slow-mo
            float dt = Time.unscaledDeltaTime;
            AnimateEnemyCounter(dt);
            AnimateAmmo(dt);
            AnimateTimer(dt);
            AnimateCountdown(dt);
            AnimateVictory(dt);
        }

        private void AnimateEnemyCounter(float dt)
        {
            if (_killTimer < 0f) return;
            _killTimer += dt;
            float t = Mathf.Clamp01(_killTimer / _killAnimDuration);
            float decay = (1f - t) * (1f - t);

            // Damped wobble: big, dips slightly under 1, settles
            float scale = 1f + (_killPunchScale - 1f) * decay * Mathf.Cos(t * Mathf.PI * 2.5f);
            _enemyCount.rectTransform.localScale = Vector3.one * scale;
            _enemyRoot.anchoredPosition = _enemyRootPos + Random.insideUnitCircle * (_killShake * decay);
            _enemyCount.color = Color.Lerp(_killFlashColor, _enemyBaseColor, t);

            if (t >= 1f)
            {
                _killTimer = -1f;
                _enemyRoot.anchoredPosition = _enemyRootPos;
                _enemyCount.rectTransform.localScale = Vector3.one;
            }
        }

        private IEnumerator FloatingMinusOne()
        {
            TextMeshProUGUI minus = NewText("-1", _enemyRoot, 46f, TextAlignmentOptions.Center, FontStyles.Bold);
            RectTransform rect = minus.rectTransform;
            Vector2 start = new Vector2(Random.Range(110f, 150f) * (Random.value < 0.5f ? -1f : 1f), -30f);
            Place(rect, new Vector2(0.5f, 1f), start, new Vector2(120f, 60f));
            minus.text = "-1";
            minus.color = _killFlashColor;

            for (float time = 0f; time < _floatDuration; time += Time.unscaledDeltaTime)
            {
                float t = time / _floatDuration;
                rect.anchoredPosition = start + Vector2.down * (_floatDistance * (1f - (1f - t) * (1f - t)));
                rect.localScale = Vector3.one * Mathf.Lerp(1.4f, 0.9f, t);
                Color c = _killFlashColor;
                c.a = 1f - t * t;
                minus.color = c;
                yield return null;
            }
            Destroy(minus.gameObject);
        }

        private void AnimateAmmo(float dt)
        {
            if (_fireTimer < 0f) return;
            _fireTimer += dt;
            float t = Mathf.Clamp01(_fireTimer / _firePunchDuration);
            _ammoCountRect.localScale = Vector3.one * Mathf.Lerp(_firePunchScale, 1f, t);
            if (t >= 1f) _fireTimer = -1f;
        }

        private void AnimateTimer(float dt)
        {
            if (_timerPunch < 0f) return;
            _timerPunch += dt;
            float t = Mathf.Clamp01(_timerPunch / 0.35f);
            float decay = (1f - t) * (1f - t);
            _timerText.rectTransform.localScale = Vector3.one * (1f + 0.35f * decay * Mathf.Cos(t * Mathf.PI * 2f));
            if (t >= 1f)
            {
                _timerPunch = -1f;
                _timerText.rectTransform.localScale = Vector3.one;
            }
        }

        private void AnimateCountdown(float dt)
        {
            if (_countdownTimer < 0f) return;
            _countdownTimer += dt;

            float pop = Mathf.Clamp01(_countdownTimer / _countdownPopDuration);
            float scale = Mathf.Lerp(_countdownPopScale, 1f, 1f - (1f - pop) * (1f - pop) * (1f - pop));
            _countdown.rectTransform.localScale = Vector3.one * scale;

            Color c = _countdown.color;
            c.a = Mathf.Clamp01(pop * 3f);
            if (_countdownIsGo && _countdownTimer > _goHold)
            {
                float fade = Mathf.Clamp01((_countdownTimer - _goHold) / _goFade);
                c.a = 1f - fade;
                _countdown.rectTransform.localScale = Vector3.one * (1f + fade * 0.4f);
                if (fade >= 1f)
                {
                    _countdown.gameObject.SetActive(false);
                    _countdownTimer = -1f;
                }
            }
            _countdown.color = c;
        }

        private void AnimateVictory(float dt)
        {
            if (_victoryTimer < 0f) return;
            _victoryTimer += dt;

            // Title slams in, then breathes
            float pop = Mathf.Clamp01(_victoryTimer / 0.3f);
            float slam = Mathf.Lerp(3f, 1f, 1f - (1f - pop) * (1f - pop) * (1f - pop));
            float breathe = 1f + 0.04f * Mathf.Sin(_victoryTimer * 3f);
            _victoryTitle.rectTransform.localScale = Vector3.one * (pop < 1f ? slam : breathe);
            Color title = _goldColor;
            title.a = Mathf.Clamp01(pop * 2f);
            _victoryTitle.color = title;

            // Clear time fades in after the title, then the record line slams in
            Color time = _textColor;
            time.a = Mathf.Clamp01((_victoryTimer - 0.35f) / 0.3f);
            _victoryTime.color = time;

            float result = Mathf.Clamp01((_victoryTimer - 0.75f) / 0.25f);
            Color r = _victoryResult.color;
            r.a = result;
            _victoryResult.color = r;
            float resultScale = Mathf.Lerp(_victoryRecord ? 2.2f : 1.3f, 1f, 1f - (1f - result) * (1f - result) * (1f - result));
            if (_victoryRecord && result >= 1f) resultScale = 1f + 0.06f * Mathf.Sin(_victoryTimer * 6f);
            _victoryResult.rectTransform.localScale = Vector3.one * resultScale;

            // Subtitle fades in last, then pulses gently so the eye keeps coming back to it
            float sub = Mathf.Clamp01((_victoryTimer - 1.1f) / 0.4f);
            Color s = _textColor;
            s.a = sub * Mathf.Lerp(0.65f, 1f, 0.5f + 0.5f * Mathf.Sin(_victoryTimer * 4f));
            _victorySub.color = s;
        }

        #endregion

        #region Helpers

        // Fixed-width digits so the running clock doesn't jitter sideways
        private static string Mono(string time) => $"<mspace=0.6em>{time}</mspace>";

        private static string FormatEnemies(int remaining, int total) =>
            $"{remaining}<size=55%><alpha=#99> / {total}</size>";

        private static RectTransform NewRect(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            Place(rect, anchor, pos, size);
            return rect;
        }

        private static void Place(RectTransform rect, Vector2 anchor, Vector2 pos, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = anchor;
            rect.anchoredPosition = pos;
            rect.sizeDelta = size;
        }

        private TextMeshProUGUI NewText(string name, Transform parent, float size, TextAlignmentOptions align, FontStyles style)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var text = go.AddComponent<TextMeshProUGUI>();
            text.fontSize = size;
            text.alignment = align;
            text.fontStyle = style;
            text.color = _textColor;
            text.raycastTarget = false;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
            return text;
        }

        #endregion
    }
}
