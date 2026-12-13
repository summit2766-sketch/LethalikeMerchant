using UnityEngine;

/// 사람마다 다른 설정. ESC 메뉴에서 바꾸고 이 PC에 저장된다.
public static class Options
{
    private static float brightness = -1f, volume = -1f, shake = -1f;
    /// 화면 밝기. 1이 기본, 0.6~1.8.
    public static float Brightness
    {
        get { if (brightness < 0f) brightness = PlayerPrefs.GetFloat("dm.brightness", 1f); return brightness; }
        set { brightness = Mathf.Clamp(value, 0.6f, 1.8f); PlayerPrefs.SetFloat("dm.brightness", brightness); }
    }
    /// 전체 소리 크기. 0~1.
    public static float Volume
    {
        get { if (volume < 0f) volume = PlayerPrefs.GetFloat("dm.volume", 0.8f); return volume; }
        set { volume = Mathf.Clamp01(value); PlayerPrefs.SetFloat("dm.volume", volume); }
    }
    /// 화면 흔들림 세기. 1이 기본, 0이면 흔들리지 않는다. 0~1.5.
    public static float Shake
    {
        get { if (shake < 0f) shake = PlayerPrefs.GetFloat("dm.shake", 1f); return shake; }
        set { shake = Mathf.Clamp(value, 0f, 1.5f); PlayerPrefs.SetFloat("dm.shake", shake); }
    }
}
