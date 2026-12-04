using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using MyFPS.Combat;

namespace MyFPS.UI
{
    /// <summary>
    /// Screen side of the player's health, built at runtime on its own overlay canvas (no prefab or sprite needed):
    ///   - hit: red vignette flash + an arc on the screen edge pointing to where the shot came from
    ///   - low health: the vignette stays on and beats like a heart
    ///   - bottom left: health bar with a white "chip" that drains after the hit; gold + "INVINCIBLE" in invincible mode
    ///   - death: the screen goes dark red, "YOU DIED" slams in, then two buttons: restart / restart invincible
    /// Created automatically by PlayerHealth.
    /// </summary>
    public class DamageOverlay : MonoBehaviour
    {
        [Header("Colors")]
        [SerializeField] private Color _damageColor = new Color(0.85f, 0.05f, 0.03f);
        [SerializeField] private Color _invincibleColor = new Color(1f, 0.78f, 0.22f);
        [SerializeField] private Color _barColor = new Color(0.92f, 0.95f, 0.92f);
        [SerializeField] private Color _barLowColor = new Color(1f, 0.25f, 0.2f);

        [Header("Hit")]
        [SerializeField] private float _flashPerHit = 0.45f;
        [SerializeField] private float _flashPerDamage = 0.012f;
        [SerializeField] private float _flashDecay = 2.2f;          // per second
        [SerializeField] private float _indicatorDuration = 1.1f;
        [SerializeField] private float _barShake = 8f;              // pixels

        [Header("Low Health")]
        [SerializeField, Range(0f, 1f)] private float _lowHealthFraction = 0.35f;
        [SerializeField] private float _heartRate = 1.6f;           // beats per second at zero health

        [Header("Death Screen")]
        [Tooltip("Real seconds between the death and the menu, so the death cam reads first.")]
        [SerializeField] private float _deathScreenDelay = 1.2f;
        [SerializeField] private float _deathFadeDuration = 0.5f;

        private const int IndicatorCount = 6;

        private PlayerHealth _player;
        private RectTransform _canvasRect;

        // Vignette
        private Image _vignette;
        private float _flash;
        private float _healthFraction = 1f;

        // Direction indicators
        private readonly Image[] _indicators = new Image[IndicatorCount];
        private readonly float[] _indicatorTimers = new float[IndicatorCount];
        private readonly Vector3[] _indicatorSources = new Vector3[IndicatorCount];
        private int _nextIndicator;

        // Health bar
        private RectTransform _barRoot;
        private Vector2 _barRootPos;
        private RectTransform _barFill;
        private RectTransform _barChip;
        private Image _barFillImage;
        private TextMeshProUGUI _healthText;
        private TextMeshProUGUI _healthLabel;
        private float _chipFraction = 1f;
        private float _chipDelay;
        private float _barShakeTimer = -1f;

        // Death screen
        private CanvasGroup _deathGroup;
        private Image _deathBackground;
        private TextMeshProUGUI _deathTitle;
        private TextMeshProUGUI _deathSub;
        private CanvasGroup _buttonsGroup;
        private float _deathTimer = -1f;
        private bool _timeFrozen;

        private bool Invincible => PlayerHealth.InvincibleMode;

        #region Build

        private void Awake()
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 60; // above GameHUD
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            gameObject.AddComponent<GraphicRaycaster>();
            _canvasRect = (RectTransform)transform;

            BuildVignette();
            BuildIndicators();
            BuildHealthBar();
            BuildDeathScreen();
        }

        private void BuildVignette()
        {
            _vignette = NewImage("Vignette", _canvasRect, CreateVignetteSprite());
            Stretch(_vignette.rectTransform);
            SetAlpha(_vignette, 0f);
        }

        private void BuildIndicators()
        {
            Sprite arc = CreateArcSprite();
            for (int i = 0; i < IndicatorCount; i++)
            {
                Image img = NewImage("HitDirection", _canvasRect, arc);
                Place(img.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(620f, 620f));
                img.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                img.gameObject.SetActive(false);
                _indicators[i] = img;
                _indicatorTimers[i] = -1f;
            }
        }

        private void BuildHealthBar()
        {
            _barRoot = NewRect("Health", _canvasRect, new Vector2(0f, 0f), new Vector2(60f, 50f), new Vector2(420f, 110f));
            _barRootPos = _barRoot.anchoredPosition;

            _healthLabel = NewText("Label", _barRoot, 22f, TextAlignmentOptions.BottomLeft);
            Place(_healthLabel.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 64f), new Vector2(420f, 30f));
            _healthLabel.characterSpacing = 12f;

            _healthText = NewText("Value", _barRoot, 56f, TextAlignmentOptions.BottomLeft);
            Place(_healthText.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 18f), new Vector2(420f, 60f));

            RectTransform track = NewImage("Track", _barRoot, null).rectTransform;
            Place(track, new Vector2(0f, 0f), Vector2.zero, new Vector2(420f, 14f));
            track.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.45f);

            Image chip = NewImage("Chip", track, null);
            chip.color = new Color(1f, 1f, 1f, 0.85f);
            _barChip = chip.rectTransform;
            Stretch(_barChip);

            _barFillImage = NewImage("Fill", track, null);
            _barFill = _barFillImage.rectTransform;
            Stretch(_barFill);

            RefreshHealthBar(1f, 100f);
        }

        private void BuildDeathScreen()
        {
            RectTransform root = NewRect("DeathScreen", _canvasRect, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            Stretch(root);
            _deathGroup = root.gameObject.AddComponent<CanvasGroup>();

            _deathBackground = NewImage("Background", root, null);
            Stretch(_deathBackground.rectTransform);
            _deathBackground.color = new Color(0.12f, 0f, 0f, 0.8f);

            _deathTitle = NewText("Title", root, 150f, TextAlignmentOptions.Center);
            Place(_deathTitle.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 170f), new Vector2(1400f, 180f));
            _deathTitle.color = _damageColor;
            _deathTitle.outlineWidth = 0.2f;
            _deathTitle.characterSpacing = 6f;
            _deathTitle.text = "YOU DIED";

            _deathSub = NewText("Subtitle", root, 32f, TextAlignmentOptions.Center);
            Place(_deathSub.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 60f), new Vector2(1400f, 50f));
            _deathSub.color = new Color(1f, 1f, 1f, 0.7f);
            _deathSub.text = "";

            RectTransform buttons = NewRect("Buttons", root, new Vector2(0.5f, 0.5f), new Vector2(0f, -90f), new Vector2(900f, 90f));
            _buttonsGroup = buttons.gameObject.AddComponent<CanvasGroup>();
            NewButton("Restart", buttons, new Vector2(-225f, 0f), "RESTART", Color.white,
                () => PlayerHealth.Restart(false));
            NewButton("RestartInvincible", buttons, new Vector2(225f, 0f), "RESTART INVINCIBLE", _invincibleColor,
                () => PlayerHealth.Restart(true));

            SetDeathScreenVisible(false);
        }

        #endregion

        #region Player events

        private void Start()
        {
            _player = FindAnyObjectByType<PlayerHealth>();
            if (_player == null)
            {
                _barRoot.gameObject.SetActive(false);
                return;
            }

            _player.Damaged += HandleDamaged;
            _player.HealthChanged += HandleHealthChanged;
            _player.Died += HandleDied;
            HandleHealthChanged(_player.Health.CurrentHealth, _player.Health.MaxHealth);
            _chipFraction = _healthFraction;
        }

        private void OnDestroy()
        {
            if (_player == null) return;
            _player.Damaged -= HandleDamaged;
            _player.HealthChanged -= HandleHealthChanged;
            _player.Died -= HandleDied;
        }

        private void HandleDamaged(float amount, Vector3 hitPoint)
        {
            _flash = Mathf.Clamp01(_flash + _flashPerHit + amount * _flashPerDamage);
            _barShakeTimer = 0f;
            ShowIndicator(hitPoint);
        }

        private void HandleHealthChanged(float current, float max)
        {
            float previous = _healthFraction;
            _healthFraction = max > 0f ? current / max : 0f;
            if (_healthFraction < previous) _chipDelay = 0.35f; // chip waits, then drains
            else _chipFraction = Mathf.Max(_chipFraction, _healthFraction);
            RefreshHealthBar(_healthFraction, current);
        }

        private void HandleDied()
        {
            _flash = 1f;
            _deathTimer = 0f;
            _barRoot.gameObject.SetActive(false);
            foreach (Image indicator in _indicators) indicator.gameObject.SetActive(false);
        }

        #endregion

        #region Animation

        private void Update()
        {
            // Unscaled: keeps animating through the death slow motion and the frozen death screen
            float dt = Time.unscaledDeltaTime;
            AnimateVignette(dt);
            AnimateIndicators(dt);
            AnimateHealthBar(dt);
            AnimateDeathScreen(dt);
        }

        private void AnimateVignette(float dt)
        {
            _flash = Mathf.Max(0f, _flash - _flashDecay * dt);

            float lowHealth = 0f;
            bool alive = _deathTimer < 0f;
            if (alive && !Invincible && _healthFraction > 0f && _healthFraction < _lowHealthFraction)
            {
                // Heartbeat: two quick thumps per beat, faster and stronger the closer to death
                float danger = 1f - _healthFraction / _lowHealthFraction;
                float rate = Mathf.Lerp(_heartRate * 0.6f, _heartRate, danger);
                float phase = Mathf.Repeat(Time.unscaledTime * rate, 1f);
                float beat = Mathf.Exp(-phase * 14f) + (phase > 0.22f ? 0.6f * Mathf.Exp(-(phase - 0.22f) * 14f) : 0f);
                lowHealth = Mathf.Lerp(0.25f, 0.55f, danger) + 0.25f * beat;
            }

            Color c = Invincible ? _invincibleColor : _damageColor;
            c.a = Mathf.Clamp01(Mathf.Max(_flash * 0.85f, lowHealth));
            _vignette.color = c;
        }

        private void ShowIndicator(Vector3 hitPoint)
        {
            if (_player == null) return;
            int i = _nextIndicator;
            _nextIndicator = (_nextIndicator + 1) % IndicatorCount;
            _indicatorSources[i] = hitPoint;
            _indicatorTimers[i] = 0f;
            _indicators[i].gameObject.SetActive(true);
            UpdateIndicatorRotation(i);
        }

        private void AnimateIndicators(float dt)
        {
            Color baseColor = Invincible ? _invincibleColor : _damageColor;
            for (int i = 0; i < IndicatorCount; i++)
            {
                if (_indicatorTimers[i] < 0f) continue;
                _indicatorTimers[i] += dt;
                float t = _indicatorTimers[i] / _indicatorDuration;
                if (t >= 1f)
                {
                    _indicatorTimers[i] = -1f;
                    _indicators[i].gameObject.SetActive(false);
                    continue;
                }

                UpdateIndicatorRotation(i); // keeps pointing at the source while the player turns
                Color c = baseColor;
                c.a = t < 0.6f ? 1f : 1f - (t - 0.6f) / 0.4f;
                _indicators[i].color = c;
                _indicators[i].rectTransform.localScale = Vector3.one * Mathf.Lerp(1.12f, 1f, Mathf.Clamp01(t * 6f));
            }
        }

        private void UpdateIndicatorRotation(int i)
        {
            Transform p = _player.transform;
            Vector3 dir = _indicatorSources[i] - p.position;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f) dir = p.forward;
            float angle = Vector3.SignedAngle(p.forward, dir, Vector3.up); // + = to the right
            _indicators[i].rectTransform.localRotation = Quaternion.Euler(0f, 0f, -angle);
        }

        private void AnimateHealthBar(float dt)
        {
            if (_chipDelay > 0f) _chipDelay -= dt;
            else _chipFraction = Mathf.MoveTowards(_chipFraction, _healthFraction, dt * 0.8f);
            _barChip.anchorMax = new Vector2(_chipFraction, 1f);
            _barChip.offsetMax = Vector2.zero;

            if (_barShakeTimer >= 0f)
            {
                _barShakeTimer += dt;
                float t = Mathf.Clamp01(_barShakeTimer / 0.3f);
                _barRoot.anchoredPosition = _barRootPos + Random.insideUnitCircle * (_barShake * (1f - t) * (1f - t));
                if (t >= 1f)
                {
                    _barShakeTimer = -1f;
                    _barRoot.anchoredPosition = _barRootPos;
                }
            }
        }

        private void RefreshHealthBar(float fraction, float current)
        {
            _barFill.anchorMax = new Vector2(fraction, 1f);
            _barFill.offsetMax = Vector2.zero;

            if (Invincible)
            {
                _barFillImage.color = _invincibleColor;
                _healthText.color = _invincibleColor;
                _healthLabel.color = _invincibleColor;
                _healthLabel.text = "INVINCIBLE";
            }
            else
            {
                bool low = fraction < _lowHealthFraction;
                _barFillImage.color = low ? _barLowColor : _barColor;
                _healthText.color = low ? _barLowColor : Color.white;
                _healthLabel.color = new Color(1f, 1f, 1f, 0.6f);
                _healthLabel.text = "HEALTH";
            }
            _healthText.text = Mathf.CeilToInt(current).ToString();
        }

        private void AnimateDeathScreen(float dt)
        {
            if (_deathTimer < 0f) return;
            _deathTimer += dt;
            float t = _deathTimer - _deathScreenDelay;
            if (t < 0f) return;

            if (!_deathGroup.gameObject.activeSelf)
            {
                SetDeathScreenVisible(true);
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                EnsureEventSystem();
            }

            float fade = Mathf.Clamp01(t / _deathFadeDuration);
            _deathGroup.alpha = fade;
            if (fade >= 1f && !_timeFrozen)
            {
                _timeFrozen = true;
                Time.timeScale = 0f; // freeze the world behind the menu; RestartScene sets it back to 1
            }

            // Title slams in, then breathes
            float pop = Mathf.Clamp01(t / 0.35f);
            float slam = Mathf.Lerp(2.6f, 1f, 1f - (1f - pop) * (1f - pop) * (1f - pop));
            _deathTitle.rectTransform.localScale = Vector3.one * (pop < 1f ? slam : 1f + 0.03f * Mathf.Sin(t * 2.5f));

            // Buttons slide up and become clickable after the slam
            float buttons = Mathf.Clamp01((t - 0.45f) / 0.35f);
            _buttonsGroup.alpha = buttons;
            _buttonsGroup.interactable = _buttonsGroup.blocksRaycasts = buttons > 0.5f;
            ((RectTransform)_buttonsGroup.transform).anchoredPosition = new Vector2(0f, -90f - 30f * (1f - buttons) * (1f - buttons));
        }

        private void SetDeathScreenVisible(bool visible)
        {
            _deathGroup.gameObject.SetActive(visible);
            _deathGroup.alpha = 0f;
            _buttonsGroup.alpha = 0f;
            _buttonsGroup.interactable = _buttonsGroup.blocksRaycasts = false;
            if (visible)
                _deathSub.text = Invincible ? "Even invincible? Impressive." : "Try again, or come back invincible";
        }

        private static void EnsureEventSystem()
        {
            if (EventSystem.current != null || FindAnyObjectByType<EventSystem>() != null) return;
            new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
        }

        #endregion

        #region Helpers

        private static Sprite CreateVignetteSprite()
        {
            const int size = 256;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "DamageVignette" };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (x + 0.5f) / size * 2f - 1f;
                float v = (y + 0.5f) / size * 2f - 1f;
                float d = Mathf.Sqrt(u * u + v * v) / Mathf.Sqrt(2f); // 0 centre, 1 corner
                float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.42f, 0.95f, d));
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
            tex.SetPixels32(pixels);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        /// <summary>A short arc at the top of the texture; rotated around the screen centre to point at the shooter.</summary>
        private static Sprite CreateArcSprite()
        {
            const int size = 256;
            const float halfAngle = 26f;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "DamageArc" };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (x + 0.5f) / size * 2f - 1f;
                float v = (y + 0.5f) / size * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v);
                float angle = Mathf.Abs(Mathf.Atan2(u, v) * Mathf.Rad2Deg); // 0 straight up
                float radial = 1f - Mathf.Abs(r - 0.9f) / 0.06f;
                float angular = 1f - angle / halfAngle;
                float a = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(radial)) * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(angular));
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
            tex.SetPixels32(pixels);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        private void NewButton(string name, Transform parent, Vector2 pos, string label, Color textColor, UnityEngine.Events.UnityAction onClick)
        {
            Image bg = NewImage(name, parent, null);
            Place(bg.rectTransform, new Vector2(0.5f, 0.5f), pos, new Vector2(420f, 84f));
            bg.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            bg.raycastTarget = true;
            bg.color = Color.white;

            var outline = bg.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(textColor.r, textColor.g, textColor.b, 0.8f);
            outline.effectDistance = new Vector2(2f, -2f);

            var button = bg.gameObject.AddComponent<Button>();
            button.targetGraphic = bg;
            ColorBlock colors = button.colors;
            colors.normalColor = new Color(0.08f, 0.02f, 0.02f, 0.85f);
            colors.highlightedColor = new Color(0.45f, 0.06f, 0.05f, 0.95f);
            colors.pressedColor = new Color(0.7f, 0.1f, 0.08f, 1f);
            colors.selectedColor = colors.normalColor;
            colors.fadeDuration = 0.08f;
            button.colors = colors;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(onClick);

            TextMeshProUGUI text = NewText("Label", bg.rectTransform, 32f, TextAlignmentOptions.Center);
            Stretch(text.rectTransform);
            text.characterSpacing = 6f;
            text.color = textColor;
            text.text = label;
        }

        private static RectTransform NewRect(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            Place(rect, anchor, pos, size);
            return rect;
        }

        private static Image NewImage(string name, Transform parent, Sprite sprite)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.sprite = sprite;
            img.raycastTarget = false;
            return img;
        }

        private static TextMeshProUGUI NewText(string name, Transform parent, float size, TextAlignmentOptions align)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var text = go.AddComponent<TextMeshProUGUI>();
            text.fontSize = size;
            text.alignment = align;
            text.fontStyle = FontStyles.Bold;
            text.color = Color.white;
            text.raycastTarget = false;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
            return text;
        }

        private static void Place(RectTransform rect, Vector2 anchor, Vector2 pos, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = anchor;
            rect.anchoredPosition = pos;
            rect.sizeDelta = size;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private static void SetAlpha(Graphic g, float a)
        {
            Color c = g.color;
            c.a = a;
            g.color = c;
        }

        #endregion
    }
}
