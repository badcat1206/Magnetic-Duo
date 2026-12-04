using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

// M키로 화면 오른쪽 위의 전체 맵을 열고 닫음 (봇과 배경 그림은 표시하지 않음)
// 맵이 열려 있는 동안 봇 조작(이동·점프·Q·E·Tab)만 막고 나머지는 그대로 진행, ESC를 누르면 맵만 닫힘 (PauseMenu에서 처리)
// 맵 범위는 같은 오브젝트의 CameraFollow 맵 경계를 사용
// 맵 카메라 → 렌더 텍스처 → UI 이미지로 띄워서 배경색의 투명도(A)가 적용됨
// 테두리를 맵 비율에 맞춰 가로로 늘려(평평한 두 구간만 늘림) 안쪽 칸을 맵이 채우게 함, 가장자리 여백은 배경색
[RequireComponent(typeof(Camera), typeof(CameraFollow))]
public class MapView : MonoBehaviour
{
    [Header("맵 창 최대 크기 (화면 대비 비율, 테두리 비율에 맞춰 이 안에 들어가게 맞춤)")]
    [SerializeField] private float maxWidth = 0.5f;
    [SerializeField] private float maxHeight = 0.5f;
    [SerializeField] private float margin = 0.01f;

    [Header("맵 배경 / 테두리")]
    [Tooltip("배경 그림 대신 맵 뒤를 채울 색 (A값을 낮추면 뒤의 게임 화면이 비침)")]
    [SerializeField] private Color backgroundColor = new Color(0.06f, 0.08f, 0.14f, 0.8f);
    [Tooltip("맵 창 테두리 이미지 (비우면 테두리 없이 맵만 표시)")]
    [SerializeField] private Sprite frameSprite;
    [Tooltip("테두리 이미지에서 맵이 보이는 안쪽 칸 (이미지 전체를 0~1로 본 비율, X·Y는 왼쪽 아래 기준)")]
    [SerializeField] private Rect frameScreenArea = new Rect(0.0775f, 0.1247f, 0.8555f, 0.7274f);
    [Tooltip("맵 비율에 맞춰 테두리를 가로로 늘릴 때 늘어나는 왼쪽 구간 (이미지 가로를 0~1로 본 시작·끝). 모서리·카메라 홈·점은 늘어나지 않게 그 사이 평평한 곳으로 지정")]
    [SerializeField] private Vector2 frameStretchLeft = new Vector2(0.208f, 0.337f);
    [Tooltip("늘어나는 오른쪽 구간 (왼쪽 구간과 같은 방식). 두 구간이 같은 길이만큼 늘어나 카메라 홈은 가운데 유지")]
    [SerializeField] private Vector2 frameStretchRight = new Vector2(0.663f, 0.761f);
    [Tooltip("안쪽 칸 가장자리와 맵 사이 여백 (안쪽 칸 높이 대비)")]
    [SerializeField] private float screenPadding = 0.03f;

    [Header("열고 닫는 연출 (열 때 화면 위에서 내려오고, 닫을 때 위로 올라감)")]
    [SerializeField] private float slideDuration = 0.4f;

    // 안쪽 칸의 배경색을 테두리 밑으로 살짝 더 넓혀 칸 가장자리에 틈이 보이지 않게 함 (창 크기 대비)
    private const float ScreenAreaBleed = 0.005f;

    private Camera mapCamera;
    private RenderTexture mapTexture;
    private GameObject mapCanvas;
    private RectTransform mapWindow;
    private RawImage mapImage;
    private readonly RawImage[] frameParts = new RawImage[5];    // 고정·늘림·고정·늘림·고정
    private readonly Image[] screenFills = new Image[4];
    private Rect mapBounds;
    private float slideOffset = 1f;    // 0 = 제자리, 1 = 화면 위쪽 밖으로 완전히 숨음
    private Tween slideTween;

    public static MapView Instance { get; private set; }
    public bool IsOpen { get; private set; }

    void Awake()
    {
        Instance = this;
    }

    void Start()
    {
        Camera mainCamera = GetComponent<Camera>();
        mapBounds = GetComponent<CameraFollow>().MapBounds;

        // 오디오 리스너·MainCamera 태그 없이 카메라만 가진 별도 오브젝트
        mapCamera = new GameObject("MapCamera").AddComponent<Camera>();
        mapCamera.CopyFrom(mainCamera);
        mapCamera.cullingMask &= ~LayerMask.GetMask("NBot", "SBot", "Background"); // 봇과 배경 그림은 맵에 표시하지 않음
        mapCamera.clearFlags = CameraClearFlags.SolidColor;
        mapCamera.allowHDR = false; // 배경색의 투명도가 텍스처에 그대로 남도록
        mapCamera.orthographicSize = mapBounds.height / 2f;
        mapCamera.transform.position = new Vector3(mapBounds.center.x, mapBounds.center.y, mainCamera.transform.position.z);
        mapCamera.enabled = false;

        // HUD·일시정지·페이드 UI보다 아래에 그려지는 캔버스
        mapCanvas = new GameObject("MapCanvas", typeof(Canvas));
        Canvas canvas = mapCanvas.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = -1;

        // 맵 창 = 테두리 이미지 전체 크기. 안에 배경색 → 맵 → 테두리 순서로 그림 (테두리가 맨 위)
        mapWindow = new GameObject("MapWindow", typeof(RectTransform)).GetComponent<RectTransform>();
        mapWindow.SetParent(mapCanvas.transform, false);

        // 안쪽 칸에서 맵이 덮지 않는 부분을 채우는 배경색 (위, 아래, 왼쪽, 오른쪽)
        for (int i = 0; i < screenFills.Length; i++)
        {
            screenFills[i] = new GameObject("MapScreenFill", typeof(Image)).GetComponent<Image>();
            screenFills[i].raycastTarget = false;
            screenFills[i].rectTransform.SetParent(mapWindow, false);
        }

        mapImage = new GameObject("MapImage", typeof(RawImage)).GetComponent<RawImage>();
        mapImage.raycastTarget = false;
        mapImage.rectTransform.SetParent(mapWindow, false);

        // 테두리는 다섯 조각으로 나눠 붙임 (늘림 구간 두 조각만 가로로 늘어남)
        for (int i = 0; i < frameParts.Length; i++)
        {
            frameParts[i] = new GameObject("MapFrame", typeof(RawImage)).GetComponent<RawImage>();
            frameParts[i].raycastTarget = false;
            frameParts[i].rectTransform.SetParent(mapWindow, false);
        }

        mapCanvas.SetActive(false);
    }

    void Update()
    {
        // 맵이 열린 동안 봇이 죽으면 맵을 닫고 사망 연출 진행
        if (IsOpen && IsAnyBotDead()) Close();

        if (Input.GetKeyDown(KeyCode.M))
        {
            if (IsOpen) Close();
            else if (Time.timeScale > 0f && !IsAnyBotDead()) Open(); // 일시정지 창이 떠 있거나 사망 연출 중이면 열지 않음
        }

        if (mapCanvas.activeSelf) FitToScreen();    // 닫히며 올라가는 동안에도 계속 그림
    }

    private bool IsAnyBotDead()
    {
        CharacterManager characters = CharacterManager.Instance;
        return characters != null && (characters.NBotInput.IsDead || characters.SBotInput.IsDead);
    }

    // 화면 위쪽 밖에서 제자리로 내려옴 (닫히며 올라가던 중이면 그 위치에서 다시 내려옴)
    private void Open()
    {
        IsOpen = true;
        SetBotsFrozen(true);
        FitToScreen();
        mapCamera.enabled = true;
        mapCanvas.SetActive(true);
        Slide(0f, Ease.OutCubic);
    }

    // 조작은 바로 돌려주고, 맵은 화면 위로 올라간 뒤 숨김
    public void Close()
    {
        IsOpen = false;
        SetBotsFrozen(false);
        Slide(1f, Ease.InCubic).OnComplete(() =>
        {
            mapCamera.enabled = false;
            mapCanvas.SetActive(false);
        });
    }

    // ESC 일시정지 창과 같은 방식 (일시정지로 시간이 멈춰도 끝까지 진행)
    private Tween Slide(float target, Ease ease)
    {
        slideTween?.Kill();
        slideTween = DOTween.To(() => slideOffset, value => slideOffset = value, target, slideDuration)
            .SetEase(ease)
            .SetUpdate(true)
            .SetLink(gameObject);
        return slideTween;
    }

    // 두 봇 모두 그 자리에 정지 (공중에서도 멈춤, 자성 등 나머지는 그대로 작동)
    private void SetBotsFrozen(bool frozen)
    {
        CharacterManager characters = CharacterManager.Instance;
        if (characters == null) return;
        characters.NBotInput.GetComponent<PlayerMovement>().SetFrozen(frozen);
        characters.SBotInput.GetComponent<PlayerMovement>().SetFrozen(frozen);
    }

    // 맵이 안쪽 칸 높이를 채우도록 테두리를 가로로 늘리고, 그 비율로 오른쪽 위 창 크기를 계산
    // (창 크기가 바뀌거나 인스펙터 값을 바꿔도 바로 반영)
    private void FitToScreen()
    {
        bool hasFrame = frameSprite != null;
        float mapAspect = mapBounds.width / mapBounds.height;

        // 테두리 원본 크기(스프라이트 픽셀)와 안쪽 칸까지의 테두리 두께
        Vector2 frameSize = hasFrame ? frameSprite.rect.size : new Vector2(mapAspect, 1f);
        Rect area = hasFrame ? frameScreenArea : new Rect(0f, 0f, 1f, 1f);
        float insetL = area.xMin * frameSize.x;
        float insetR = (1f - area.xMax) * frameSize.x;
        float insetB = area.yMin * frameSize.y;
        float insetT = (1f - area.yMax) * frameSize.y;
        float holeW = frameSize.x - insetL - insetR;
        float holeH = frameSize.y - insetB - insetT;
        float pad = hasFrame ? screenPadding * holeH : 0f;

        // 맵이 안쪽 칸 높이(여백 제외)를 채울 만큼 테두리를 가로로 늘림 (맵이 더 좁으면 늘리지 않음)
        float extra = Mathf.Max(0f, mapAspect * (holeH - 2f * pad) + 2f * pad - holeW);
        float fw = frameSize.x + extra;
        float fh = frameSize.y;

        // 창 크기 (화면 대비 비율)
        float windowAspect = fw / fh;
        float screenAspect = (float)Screen.width / Screen.height;
        float w = maxWidth;
        float h = w * screenAspect / windowAspect;
        if (h > maxHeight)
        {
            h = maxHeight;
            w = h * windowAspect / screenAspect;
        }
        // 열고 닫는 연출: 숨은 상태(1)면 창 높이+여백만큼 올라가 화면 위쪽 밖에 놓임
        float slideUp = (h + margin) * slideOffset;
        Place(mapWindow, new Vector2(1f - margin - w, 1f - margin - h + slideUp), new Vector2(1f - margin, 1f - margin + slideUp));

        // 안쪽 칸(창 대비 비율)과, 그 안에 여백을 두고 비율 그대로 가장 크게 넣은 맵
        Rect hole = Rect.MinMaxRect(insetL / fw, insetB / fh, (fw - insetR) / fw, (fh - insetT) / fh);
        float mapW = holeW + extra - 2f * pad;    // 스프라이트 픽셀
        float mapH = mapW / mapAspect;
        if (mapH > holeH - 2f * pad)
        {
            mapH = holeH - 2f * pad;
            mapW = mapH * mapAspect;
        }
        Vector2 mapMin = new Vector2(hole.center.x - mapW / fw / 2f, hole.center.y - mapH / fh / 2f);
        Vector2 mapMax = new Vector2(hole.center.x + mapW / fw / 2f, hole.center.y + mapH / fh / 2f);
        Place(mapImage.rectTransform, mapMin, mapMax);

        // 안쪽 칸에서 맵이 덮지 않는 부분을 배경색으로 채움 (서로 겹치지 않게 → 배경색 투명도가 그대로 적용)
        float bleed = hasFrame ? ScreenAreaBleed : 0f;
        Vector2 fillMin = new Vector2(hole.xMin - bleed, hole.yMin - bleed);
        Vector2 fillMax = new Vector2(hole.xMax + bleed, hole.yMax + bleed);
        Place(screenFills[0].rectTransform, new Vector2(fillMin.x, mapMax.y), fillMax);                          // 위
        Place(screenFills[1].rectTransform, fillMin, new Vector2(fillMax.x, mapMin.y));                          // 아래
        Place(screenFills[2].rectTransform, new Vector2(fillMin.x, mapMin.y), new Vector2(mapMin.x, mapMax.y));  // 왼쪽
        Place(screenFills[3].rectTransform, new Vector2(mapMax.x, mapMin.y), new Vector2(fillMax.x, mapMax.y));  // 오른쪽
        foreach (Image fill in screenFills) fill.color = backgroundColor;

        PlaceFrame(hasFrame, fw, extra);

        // 맵 이미지의 실제 픽셀 크기로 렌더 텍스처 생성 (크기가 바뀌면 다시 만듦)
        float pixelsPerFramePixel = h * Screen.height / fh;
        int pw = Mathf.Max(1, Mathf.RoundToInt(mapW * pixelsPerFramePixel));
        int ph = Mathf.Max(1, Mathf.RoundToInt(mapH * pixelsPerFramePixel));
        if (mapTexture == null || mapTexture.width != pw || mapTexture.height != ph)
        {
            ReleaseTexture();
            mapTexture = new RenderTexture(pw, ph, 24);
            mapCamera.targetTexture = mapTexture;
            mapCamera.ResetAspect();
            mapImage.texture = mapTexture;
        }

        mapCamera.backgroundColor = backgroundColor;
    }

    // 테두리를 고정·늘림·고정·늘림·고정 다섯 조각으로 잘라 이어 붙임
    // 늘어난 길이(extra)는 두 늘림 구간이 반씩 나눠 가짐 → 모서리·카메라 홈·점은 원래 모양 그대로
    private void PlaceFrame(bool hasFrame, float fw, float extra)
    {
        foreach (RawImage part in frameParts) part.enabled = hasFrame;
        if (!hasFrame) return;

        Texture texture = frameSprite.texture;
        Rect source = frameSprite.textureRect;
        float x = 0f;
        for (int i = 0; i < frameParts.Length; i++)
        {
            float from = FrameCut(i);
            float to = FrameCut(i + 1);
            float sourceW = (to - from) * source.width;
            float width = sourceW + (i == 1 || i == 3 ? extra / 2f : 0f);

            Place(frameParts[i].rectTransform, new Vector2(x / fw, 0f), new Vector2((x + width) / fw, 1f));
            frameParts[i].texture = texture;
            frameParts[i].uvRect = new Rect((source.x + from * source.width) / texture.width, source.y / texture.height,
                                            sourceW / texture.width, source.height / texture.height);
            x += width;
        }
    }

    // 다섯 조각의 경계 (테두리 이미지 가로를 0~1로 본 위치)
    private float FrameCut(int index) => index switch
    {
        0 => 0f,
        1 => frameStretchLeft.x,
        2 => frameStretchLeft.y,
        3 => frameStretchRight.x,
        4 => frameStretchRight.y,
        _ => 1f,
    };

    // 부모 기준 비율(0~1) 영역에 꽉 차게 배치
    private static void Place(RectTransform rect, Vector2 anchorMin, Vector2 anchorMax)
    {
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private void ReleaseTexture()
    {
        if (mapTexture == null) return;
        if (mapCamera != null) mapCamera.targetTexture = null;
        mapTexture.Release();
        Destroy(mapTexture);
        mapTexture = null;
    }

    void OnDestroy()
    {
        ReleaseTexture();
    }
}
