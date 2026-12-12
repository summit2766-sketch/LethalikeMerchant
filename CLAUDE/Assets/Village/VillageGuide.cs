#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
#define MAP_INPUT
using UnityEngine.InputSystem;
#endif
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class VillageGuide : MonoBehaviour
{
    [SerializeField] Camera eyes;
    Camera map;
    Font font;
    bool nearWagon;
    bool menu;
    readonly Vector3[] places =
    {
        new Vector3(-3,0,17), new Vector3(-10.6f,0,-6.6f), new Vector3(1.5f,0,2),
        new Vector3(-12,0,5), new Vector3(-15,0,-.7f), new Vector3(10.66f,0,-7.4f),
        new Vector3(11,0,-13.4f)
    };
    readonly string[] labels = { "길드 본관", "주점 · 용병 모집소", "분수 광장", "창고", "장물 판매대", "원정 마차", "남문" };

    void Start()
    {
        map = new GameObject("마을 지도").AddComponent<Camera>();
        map.enabled = false;
        map.CopyFrom(eyes);
        map.transform.SetPositionAndRotation(new Vector3(0,55,7.4f),Quaternion.Euler(90,0,0));
        map.orthographic = true;
        map.farClipPlane = 75;
        map.depth = eyes.depth + 1;
        menu = Application.CanStreamedLevelBeLoaded("GoblinHideout");
        font = Font.CreateDynamicFontFromOSFont(new []{"Malgun Gothic","Apple SD Gothic Neo","Noto Sans CJK KR","Arial"}, 18);
    }
    void Update()
    {
#if MAP_INPUT
        bool open = Keyboard.current != null && Keyboard.current.mKey.isPressed;
        bool use = Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame;
#else
        bool open = Input.GetKey(KeyCode.M);
        bool use = Input.GetKeyDown(KeyCode.E);
#endif
        map.orthographicSize = Mathf.Max(24.7f, 23f / Mathf.Max(.1f, map.aspect));
        map.enabled = open;
        eyes.enabled = !open;
        nearWagon = !open && menu && (transform.position-places[5]).sqrMagnitude < 3.7f*3.7f;
        if (nearWagon && use && Cursor.lockState == CursorLockMode.Locked)
            SceneManager.LoadScene("GoblinHideout");
    }
    void OnDisable()
    {
        if(eyes) eyes.enabled = true;
        if(map) map.enabled = false;
    }
    void OnDestroy()
    {
        if (map) Destroy(map.gameObject);
        if (font) Destroy(font);
    }
    void OnGUI()
    {
        if(!map || (!map.enabled && !nearWagon)) return;
        var scale = Mathf.Clamp(Mathf.Min(Screen.width/1280f,Screen.height/720f), .62f, 2f);
        var text = new GUIStyle(GUI.skin.label) {alignment=TextAnchor.MiddleCenter, fontSize=Mathf.RoundToInt(16*scale),font=font};
        text.normal.textColor = new Color(1,.91f,.73f);
        void Label(Vector2 position,string title)
        {
            float width = text.CalcSize(new GUIContent(title)).x + 24*scale;
            var rect = new Rect(Mathf.Clamp(position.x-width/2,0,Mathf.Max(0,Screen.width-width)),position.y-15*scale,width,30*scale);
            GUI.color = new Color(.11f,.055f,.065f,.89f);
            GUI.DrawTexture(rect,Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(rect,title,text);
        }
        if(nearWagon) { Label(new Vector2(Screen.width*.5f,Screen.height*.84f),"E   원정 메뉴 열기"); return; }
        for (int i=0;i<places.Length;i++)
        {
            var p = map.WorldToScreenPoint(places[i]);
            Label(new Vector2(p.x,Screen.height-p.y),labels[i]);
        }
        var me=map.WorldToScreenPoint(transform.position);
        var center=new Vector2(me.x,Screen.height-me.y);
        var matrix=GUI.matrix;
        GUIUtility.RotateAroundPivot(transform.eulerAngles.y,center);
        GUI.color = new Color(1,.65f,.14f);
        GUI.DrawTexture(new Rect(center.x-6*scale,center.y-6*scale,12*scale,12*scale),Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(center.x-2*scale,center.y-16*scale,4*scale,12*scale),Texture2D.whiteTexture);
        GUI.color=Color.white;
        GUI.matrix=matrix;
    }
}
