using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL
{
    public class ErrorText : MonoBehaviour
    {
        #region Singleton
        public static ErrorText Instance
        {
            get
            {
                return _instance;
            }
        }
        private static ErrorText _instance;
        private void Awake()
        {
            if (_instance != null)
            {
                Destroy(this.gameObject);
            }
            else
            {
                _instance = this;
                DontDestroyOnLoad(this);
            }
        }
        #endregion
        public static void Create(TMPro.TextMeshPro baseText)
        {
            if (_instance != null) return;
            var Text = Instantiate(baseText);
            Text.fontSizeMax = Text.fontSizeMin = 2f;
            var instance = Text.gameObject.AddComponent<ErrorText>();
            instance.Text = Text;
            instance.name = "ErrorText";

            Text.enabled = false;
            Text.text = "NO ERROR";
            Text.color = Color.red;
            Text.outlineColor = Color.black;
            Text.alignment = TMPro.TextAlignmentOptions.Top;

            var bgObject = new GameObject("Background") { layer = LayerMask.NameToLayer("UI") };
            var bgRenderer = instance.background = bgObject.AddComponent<SpriteRenderer>();
            var bgTexture = new Texture2D(1, 1, TextureFormat.ARGB32, false) { wrapMode = TextureWrapMode.Clamp };
            bgTexture.SetPixel(0, 0, new(0f, 0f, 0f, 0.6f));
            bgTexture.Apply(false, true);
            bgRenderer.sprite = Sprite.Create(bgTexture, new(0, 0, 1, 1), new(0.5f, 1f ), 1f);
            var bgTransform = bgObject.transform;
            bgTransform.parent = instance.transform;
            bgTransform.localPosition = new(0f, TextOffsetY, 1f);
            bgTransform.localScale = new(Screen.width / 100f, 1.5f, 1f);
            bgObject.SetActive(false);
        }

        public TMPro.TextMeshPro Text;
        private SpriteRenderer background;
        public Camera Camera;
        public List<ErrorData> AllErrors = new();
        public Vector3 TextOffset = new(0, TextOffsetY, -1000f);
        public void Update()
        {
            if (AllErrors.Count == 0) return;
            bool expired = false;
            for (int i = 0; i < AllErrors.Count; i++)
            {
                var err = AllErrors[i];
                err.IncreaseTimer();
                if (err.ErrorLevel <= 1 && 8f < err.Timer) expired = true;
            }
            if (expired)
            {
                AllErrors.RemoveAll(err => err.ErrorLevel <= 1 && 8f < err.Timer);
                UpdateText();
                if (PublicFlag || NotHostFlag)
                    Destroy(this.gameObject);
            }
        }
        public void LateUpdate()
        {
            if (!Text.enabled) return;

            if (Camera == null)
                Camera = !HudManager.InstanceExists ? Camera.main : HudManager.Instance.PlayerCam.GetComponent<Camera>();
            if (Camera != null)
            {
                transform.position = AspectPosition.ComputeWorldPosition(Camera, AspectPosition.EdgeAlignments.Top, TextOffset);
            }
        }
        public void AddError(ErrorCode code)
        {
            var error = new ErrorData(code);
            if (0 < error.ErrorLevel)
                Logger.Error($"エラー発生: {error}: {error.Message}", "ErrorText");

            if (!AllErrors.Any(e => e.Code == code))
            {
                AllErrors.Add(error);
            }
            UpdateText();
        }
        public void UpdateText()
        {
            string text = "";
            int maxLevel = 0;
            foreach (var err in AllErrors)
            {
                text += $"{err.Message}\n";
                if (maxLevel < err.ErrorLevel) maxLevel = err.ErrorLevel;
            }
            if (maxLevel == 0)
            {
                Hide();
            }
            else
            {
                if (!PublicFlag && !NotHostFlag)
                    text += $"{GetString($"ErrorLevel{maxLevel}")}";
                Show();
            }
            if (GameStates.IsInGame && maxLevel != 3)
                text += $"\n{GetString("TerminateCommand")}: Shift+L+Enter";
            Text.text = text;
        }
        public void Clear()
        {
            AllErrors.RemoveAll(err => err.ErrorLevel != 3);
            UpdateText();
        }
        private void Show()
        {
            Text.enabled = true;
            background.gameObject.SetActive(true);
        }
        private void Hide()
        {
            Text.enabled = false;
            background.gameObject.SetActive(false);
        }

        public class ErrorData
        {
            public readonly ErrorCode Code;
            public readonly int ErrorType1;
            public readonly int ErrorType2;
            public readonly int ErrorLevel;
            public float Timer { get; private set; }
            public string Message => GetString(this.ToString());
            public ErrorData(ErrorCode code)
            {
                this.Code = code;
                this.ErrorType1 = (int)code / 10000;
                this.ErrorType2 = (int)code / 10 - ErrorType1 * 1000;
                this.ErrorLevel = (int)code - (int)code / 10 * 10;
                this.Timer = 0f;
            }
            public override string ToString()
            {
                return $"ERR-{ErrorType1:000}-{ErrorType2:000}-{ErrorLevel:0}";
            }
            public void IncreaseTimer() => Timer += Time.deltaTime;
        }

        public bool PublicFlag;
        public bool NotHostFlag;

        const float TextOffsetY = 0.3f;
    }
    public enum ErrorCode
    {
        Main_DictionaryError = 0010003,
        OptionKeyDuplicate = 001_010_3,
        UnsupportedVersion = 002_000_1,

        OnPlayerLeftPostfixFailedInGame = 010_000_2,
        OnPlayerLeftPostfixFailedInLobby = 010_001_2,

        NoError = 0000000,
        TestError0 = 0009000,
        TestError1 = 0009101,
        TestError2 = 0009202,
        TestError3 = 0009303,
        NotHostUnload = 000_111_1,
        ZeroVision = 003_000_1,
    }
}