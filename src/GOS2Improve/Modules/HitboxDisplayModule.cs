using System;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GOS2Improve.Modules
{
    /// <summary>
    /// Renders an exact orange hurtbox indicator matching PlayerCollisionController's live Collider2D
    /// in all battle scenes, and adds a native toggle inside the in-game Option (001_Option) menu.
    /// </summary>
    internal static class HitboxDisplayModule
    {
        private static readonly FastField<PlayerCollisionController, Collider2D> PColCollider =
            new FastField<PlayerCollisionController, Collider2D>("PlayerCollision");
        private static readonly FastField<PlayerCollisionController, int> PColInvincible =
            new FastField<PlayerCollisionController, int>("InvincibleFlg");
        private static readonly FastField<PlayerCollisionController, int> PColDodge =
            new FastField<PlayerCollisionController, int>("DodgeFlg");
        private static readonly FastField<PlayerCollisionController, int> PColSkill =
            new FastField<PlayerCollisionController, int>("SkillFlg");
        private static readonly FastField<PlayerCollisionController, int> PColSpSkill =
            new FastField<PlayerCollisionController, int>("SpSkillFlg");

        private static readonly FastField<OptionSystem, SystemSE> OptSystemSE =
            new FastField<OptionSystem, SystemSE>("SystemSE");

        private static Sprite _whiteSprite;

        public static void Initialize(Harmony harmony)
        {
            harmony.Patch(
                AccessTools.Method(typeof(PlayerCollisionController), "Start"),
                postfix: new HarmonyMethod(typeof(HitboxDisplayModule), "PlayerCollisionStartPostfix"));

            harmony.Patch(
                AccessTools.Method(typeof(OptionSystem), "Start"),
                postfix: new HarmonyMethod(typeof(HitboxDisplayModule), "OptionStartPostfix"));

            GOS2ImprovePlugin.Log.LogInfo(string.Format(
                "[HitboxDisplay] Active (ShowPlayerHitbox={0}, in-game Option toggle enabled)",
                GOS2ImprovePlugin.ShowPlayerHitbox.Value));
        }

        private static Sprite GetWhiteSprite()
        {
            if (_whiteSprite == null)
            {
                Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                Color32 white = new Color32(255, 255, 255, 255);
                tex.SetPixels32(new[] { white, white, white, white });
                tex.Apply();
                _whiteSprite = Sprite.Create(tex, new Rect(0f, 0f, 2f, 2f), new Vector2(0.5f, 0.5f), 2f);
                UnityEngine.Object.DontDestroyOnLoad(tex);
                UnityEngine.Object.DontDestroyOnLoad(_whiteSprite);
            }
            return _whiteSprite;
        }

        // ==================== Battle Scene Orange Hitbox Renderer ====================
        private static void PlayerCollisionStartPostfix(PlayerCollisionController __instance)
        {
            if (__instance == null) return;
            if (__instance.gameObject.GetComponent<PlayerHitboxOverlay>() != null) return;
            PlayerHitboxOverlay overlay = __instance.gameObject.AddComponent<PlayerHitboxOverlay>();
            overlay.Bind(__instance);
        }

        private sealed class PlayerHitboxOverlay : MonoBehaviour
        {
            private PlayerCollisionController _controller;
            private GameObject _root;
            private LineRenderer _outline;
            private SpriteRenderer _fill;
            private SpriteRenderer _core;
            private Material _lineMat;

            private static readonly Color OrangeOutlineActive = new Color(1.0f, 0.48f, 0.0f, 0.96f);
            private static readonly Color OrangeFillActive = new Color(1.0f, 0.45f, 0.0f, 0.24f);
            private static readonly Color OrangeCoreActive = new Color(1.0f, 0.78f, 0.12f, 0.98f);

            private static readonly Color OrangeOutlineInvinc = new Color(1.0f, 0.55f, 0.10f, 0.28f);
            private static readonly Color OrangeFillInvinc = new Color(1.0f, 0.50f, 0.05f, 0.06f);
            private static readonly Color OrangeCoreInvinc = new Color(1.0f, 0.72f, 0.20f, 0.30f);

            public void Bind(PlayerCollisionController ctrl)
            {
                _controller = ctrl;
                BuildVisuals();
            }

            private void BuildVisuals()
            {
                _root = new GameObject("GOS2_OrangeHitbox");
                _root.transform.SetParent(transform, false);

                // Vivid orange outline using LineRenderer in world space
                GameObject outlineGo = new GameObject("Outline");
                outlineGo.transform.SetParent(_root.transform, false);
                _outline = outlineGo.AddComponent<LineRenderer>();
                _outline.useWorldSpace = true;
                _outline.loop = true;
                _outline.startWidth = 0.06f;
                _outline.endWidth = 0.06f;
                _outline.numCornerVertices = 2;
                _outline.sortingOrder = 32700;
                Shader spriteShader = Shader.Find("Sprites/Default");
                if (spriteShader != null)
                {
                    _lineMat = new Material(spriteShader);
                    _outline.material = _lineMat;
                }
                _outline.startColor = OrangeOutlineActive;
                _outline.endColor = OrangeOutlineActive;

                // Translucent orange interior fill
                GameObject fillGo = new GameObject("Fill");
                fillGo.transform.SetParent(_root.transform, false);
                _fill = fillGo.AddComponent<SpriteRenderer>();
                _fill.sprite = GetWhiteSprite();
                _fill.color = OrangeFillActive;
                _fill.sortingOrder = 32699;

                // Bright center core point
                GameObject coreGo = new GameObject("Core");
                coreGo.transform.SetParent(_root.transform, false);
                _core = coreGo.AddComponent<SpriteRenderer>();
                _core.sprite = GetWhiteSprite();
                _core.color = OrangeCoreActive;
                _core.sortingOrder = 32701;
            }

            private void OnDestroy()
            {
                if (_lineMat != null) Destroy(_lineMat);
                if (_root != null) Destroy(_root);
            }

            private void LateUpdate()
            {
                if (_root == null || _controller == null) return;

                if (Input.GetKeyDown(KeyCode.F8))
                {
                    GOS2ImprovePlugin.ShowPlayerHitbox.Value = !GOS2ImprovePlugin.ShowPlayerHitbox.Value;
                    GOS2ImprovePlugin.Instance.Config.Save();
                }

                bool visible = GOS2ImprovePlugin.ShowPlayerHitbox.Value;
                if (_root.activeSelf != visible)
                {
                    _root.SetActive(visible);
                }
                if (!visible) return;

                Collider2D col = PColCollider.Get(_controller);
                if (col == null) col = GetComponent<Collider2D>();
                if (col == null)
                {
                    _root.SetActive(false);
                    return;
                }

                bool invincible = !col.enabled
                    || PColInvincible.Get(_controller) != 0
                    || PColDodge.Get(_controller) != 0
                    || PColSkill.Get(_controller) != 0
                    || PColSpSkill.Get(_controller) != 0;

                Color outCol = invincible ? OrangeOutlineInvinc : OrangeOutlineActive;
                Color fillCol = invincible ? OrangeFillInvinc : OrangeFillActive;
                Color coreCol = invincible ? OrangeCoreInvinc : OrangeCoreActive;

                _outline.startColor = outCol;
                _outline.endColor = outCol;
                _fill.color = fillCol;
                _core.color = coreCol;

                BoxCollider2D box = col as BoxCollider2D;
                CircleCollider2D circle = col as CircleCollider2D;

                if (box != null)
                {
                    Vector2 off = box.offset;
                    Vector2 half = box.size * 0.5f;

                    Vector3 p0 = transform.TransformPoint(new Vector3(off.x - half.x, off.y - half.y, 0f));
                    Vector3 p1 = transform.TransformPoint(new Vector3(off.x + half.x, off.y - half.y, 0f));
                    Vector3 p2 = transform.TransformPoint(new Vector3(off.x + half.x, off.y + half.y, 0f));
                    Vector3 p3 = transform.TransformPoint(new Vector3(off.x - half.x, off.y + half.y, 0f));
                    p0.z = p1.z = p2.z = p3.z = -1f;

                    float worldW = Vector3.Distance(p0, p1);
                    float worldH = Vector3.Distance(p1, p2);
                    float lineW = Mathf.Clamp(Mathf.Min(worldW, worldH) * 0.07f, 0.025f, 0.14f);
                    _outline.startWidth = lineW;
                    _outline.endWidth = lineW;

                    if (_outline.positionCount != 4) _outline.positionCount = 4;
                    _outline.SetPosition(0, p0);
                    _outline.SetPosition(1, p1);
                    _outline.SetPosition(2, p2);
                    _outline.SetPosition(3, p3);

                    _fill.transform.localPosition = new Vector3(off.x, off.y, -0.5f);
                    _fill.transform.localScale = new Vector3(Mathf.Abs(box.size.x), Mathf.Abs(box.size.y), 1f);

                    float coreSz = Mathf.Max(Mathf.Min(Mathf.Abs(box.size.x), Mathf.Abs(box.size.y)) * 0.16f, 0.05f);
                    _core.transform.localPosition = new Vector3(off.x, off.y, -1.2f);
                    _core.transform.localScale = new Vector3(coreSz, coreSz, 1f);
                }
                else if (circle != null)
                {
                    const int segs = 28;
                    Vector2 off = circle.offset;
                    float r = circle.radius;
                    if (_outline.positionCount != segs) _outline.positionCount = segs;
                    for (int i = 0; i < segs; i++)
                    {
                        float a = (float)i / segs * Mathf.PI * 2f;
                        Vector3 pt = transform.TransformPoint(new Vector3(off.x + Mathf.Cos(a) * r, off.y + Mathf.Sin(a) * r, 0f));
                        pt.z = -1f;
                        _outline.SetPosition(i, pt);
                    }
                    Vector3 center = transform.TransformPoint(new Vector3(off.x, off.y, 0f));
                    Vector3 edge = transform.TransformPoint(new Vector3(off.x + r, off.y, 0f));
                    float worldR = Vector3.Distance(center, edge);
                    float lineW = Mathf.Clamp(worldR * 0.12f, 0.025f, 0.14f);
                    _outline.startWidth = lineW;
                    _outline.endWidth = lineW;

                    _fill.transform.localPosition = new Vector3(off.x, off.y, -0.5f);
                    _fill.transform.localScale = new Vector3(r * 1.4f, r * 1.4f, 1f);
                    _core.transform.localPosition = new Vector3(off.x, off.y, -1.2f);
                    _core.transform.localScale = new Vector3(r * 0.3f, r * 0.3f, 1f);
                }
                else
                {
                    Bounds b = col.bounds;
                    Vector3 min = b.min;
                    Vector3 max = b.max;
                    if (_outline.positionCount != 4) _outline.positionCount = 4;
                    _outline.SetPosition(0, new Vector3(min.x, min.y, -1f));
                    _outline.SetPosition(1, new Vector3(max.x, min.y, -1f));
                    _outline.SetPosition(2, new Vector3(max.x, max.y, -1f));
                    _outline.SetPosition(3, new Vector3(min.x, max.y, -1f));
                    _fill.transform.position = new Vector3(b.center.x, b.center.y, -0.5f);
                    _core.transform.position = new Vector3(b.center.x, b.center.y, -1.2f);
                }
            }
        }

        // ==================== In-Game 001_Option Settings Toggle ====================
        private static void OptionStartPostfix(OptionSystem __instance)
        {
            if (__instance == null) return;
            try
            {
                BuildOptionToggle(__instance);
            }
            catch (Exception ex)
            {
                GOS2ImprovePlugin.Log.LogWarning("[HitboxDisplay] Option UI build warning: " + ex.Message);
            }
        }

        private static void BuildOptionToggle(OptionSystem opt)
        {
            Canvas canvas = opt.GetComponentInParent<Canvas>() ?? UnityEngine.Object.FindObjectOfType<Canvas>();
            if (canvas == null) return;

            if (canvas.transform.Find("GOS2_HitboxOptionRow") != null) return;

            // Grab an existing TMP font asset from the Option scene so Chinese glyphs render cleanly
            TMP_FontAsset sharedFont = null;
            Material sharedMat = null;
            TextMeshProUGUI existingTmp = canvas.GetComponentInChildren<TextMeshProUGUI>(true);
            if (existingTmp != null)
            {
                sharedFont = existingTmp.font;
                sharedMat = existingTmp.fontSharedMaterial;
            }

            // Create an unobtrusive, styled bottom-left setting bar right inside the Option Canvas
            GameObject row = new GameObject("GOS2_HitboxOptionRow", typeof(RectTransform), typeof(Image), typeof(Button));
            row.transform.SetParent(canvas.transform, false);

            RectTransform rt = row.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.03f, 0.04f);
            rt.anchorMax = new Vector2(0.03f, 0.04f);
            rt.pivot = new Vector2(0f, 0f);
            rt.anchoredPosition = new Vector2(0f, 0f);
            rt.sizeDelta = new Vector2(440f, 64f);

            Image bg = row.GetComponent<Image>();
            bg.sprite = GetWhiteSprite();
            bg.color = new Color(0.08f, 0.10f, 0.16f, 0.90f);

            // Orange indicator square on left
            GameObject badge = new GameObject("OrangeBadge", typeof(RectTransform), typeof(Image));
            badge.transform.SetParent(row.transform, false);
            RectTransform brt = badge.GetComponent<RectTransform>();
            brt.anchorMin = new Vector2(0f, 0.5f);
            brt.anchorMax = new Vector2(0f, 0.5f);
            brt.pivot = new Vector2(0f, 0.5f);
            brt.anchoredPosition = new Vector2(18f, 0f);
            brt.sizeDelta = new Vector2(22f, 22f);
            Image badgeImg = badge.GetComponent<Image>();
            badgeImg.sprite = GetWhiteSprite();

            // Label text (NOTE: configure RectTransform AFTER AddComponent<TextMeshProUGUI>,
            // because TMP's Awake resets RectTransform sizeDelta to 200x50!)
            GameObject txtGo = new GameObject("Label", typeof(RectTransform));
            txtGo.transform.SetParent(row.transform, false);

            TextMeshProUGUI tmp = null;
            Text legacyText = null;
            if (sharedFont != null)
            {
                tmp = txtGo.AddComponent<TextMeshProUGUI>();
                tmp.font = sharedFont;
                if (sharedMat != null) tmp.fontSharedMaterial = sharedMat;
                tmp.margin = Vector4.zero;
                tmp.enableWordWrapping = false;
                tmp.enableAutoSizing = true;
                tmp.fontSizeMin = 16f;
                tmp.fontSizeMax = 24f;
                tmp.fontSize = 24f;
                tmp.alignment = TextAlignmentOptions.MidlineLeft;
                tmp.raycastTarget = false;
            }
            else
            {
                legacyText = txtGo.AddComponent<Text>();
                legacyText.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
                legacyText.fontSize = 22;
                legacyText.alignment = TextAnchor.MiddleLeft;
                legacyText.raycastTarget = false;
            }

            RectTransform trt = txtGo.GetComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.pivot = new Vector2(0.5f, 0.5f);
            trt.offsetMin = new Vector2(54f, 6f);
            trt.offsetMax = new Vector2(-18f, -6f);

            Action refreshUi = delegate
            {
                bool on = GOS2ImprovePlugin.ShowPlayerHitbox.Value;
                string label = on ? "受击判定框：开启 (F8)" : "受击判定框：关闭 (F8)";
                Color accent = on ? new Color(1.0f, 0.50f, 0.0f, 1.0f) : new Color(0.42f, 0.45f, 0.52f, 0.9f);
                badgeImg.color = accent;
                bg.color = on ? new Color(0.14f, 0.10f, 0.06f, 0.92f) : new Color(0.08f, 0.10f, 0.16f, 0.88f);
                if (tmp != null)
                {
                    tmp.text = label;
                    tmp.color = on ? new Color(1.0f, 0.78f, 0.42f, 1.0f) : new Color(0.75f, 0.78f, 0.85f, 1.0f);
                }
                if (legacyText != null)
                {
                    legacyText.text = label;
                    legacyText.color = on ? new Color(1.0f, 0.78f, 0.42f, 1.0f) : new Color(0.75f, 0.78f, 0.85f, 1.0f);
                }
            };

            refreshUi();

            Button btn = row.GetComponent<Button>();
            btn.targetGraphic = bg;
            btn.onClick.AddListener(delegate
            {
                GOS2ImprovePlugin.ShowPlayerHitbox.Value = !GOS2ImprovePlugin.ShowPlayerHitbox.Value;
                GOS2ImprovePlugin.Instance.Config.Save();
                refreshUi();
                try
                {
                    SystemSE se = OptSystemSE.Get(opt);
                    if (se != null)
                    {
                        MethodInfo clickSe = AccessTools.Method(typeof(SystemSE), "SE_Select")
                            ?? AccessTools.Method(typeof(SystemSE), "SE_Decide");
                        if (clickSe != null) clickSe.Invoke(se, null);
                    }
                }
                catch { }
            });
        }
    }
}
