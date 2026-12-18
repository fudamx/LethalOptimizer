using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace LethalOptimizer.V1110;

// Unlike EventTrigger these handlers let wheel and drag events reach ScrollRect.
internal sealed class MenuFocus : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler,
    ISelectHandler, IDeselectHandler, IPointerDownHandler, IPointerUpHandler
{
    internal Action show;
    internal Image background;
    internal TerminalInk tab;
    internal Color normal;
    bool inside,selected,down;
    void Tint()
    {
        if(tab) tab.Highlight(inside);
        if(background) background.color=down ? new Color32(167,52,16,255) :
            inside || selected ? new Color32(113,34,11,255) : normal;
    }
    public void OnPointerEnter(PointerEventData e){inside=true;Tint();show?.Invoke();}
    public void OnPointerExit(PointerEventData e){inside=false;Tint();}
    public void OnSelect(BaseEventData e){selected=true;Tint();show?.Invoke();}
    public void OnDeselect(BaseEventData e){selected=false;Tint();}
    public void OnPointerDown(PointerEventData e){down=true;Tint();}
    public void OnPointerUp(PointerEventData e){down=false;Tint();}
    void OnDisable(){inside=selected=down=false;Tint();}
}

// Attached to the settings container, never to the persistent plugin.
internal sealed class SettingsSession : MonoBehaviour
{
    internal Action<bool> modal;
    readonly List<GameObject> panels=new();
    readonly Dictionary<ScrollRect,float> speeds=new();
    readonly Dictionary<Image,Color> colors=new();
    GameObject corner;
    internal GameObject keyBackdrop;
    Transform keyPanel;
    bool hidden;
    internal void Track(Transform t)
    {
        if(t && !panels.Contains(t.gameObject)) panels.Add(t.gameObject);
    }
    internal void Begin(Transform parent)
    {
        keyPanel=parent.Find("KeybindsPanel");
        Track(keyPanel);
        Track(parent.Find("PleaseConfirmChangesPanel"));
        Track(parent.Find("Mod Settings Container(Clone)/Mod Settings Panel"));
        Track(parent.parent.Find("ConfigMenu(Clone)"));
        foreach(var b in UnityEngine.Object.FindObjectsByType<Button>(FindObjectsSortMode.None))
            if(b.name=="ActivateButton" && b.transform.parent?.name=="GlobalScale" &&
                (b.transform.root.name=="TestOverlay(Clone)" ||
                 (b.transform.root.name=="Systems" &&
                  b.transform.root.Find("UI/Canvas/GlobalScale/ActivateButton")==b.transform)))
            {
                corner=b.gameObject;
                corner.SetActive(false);
                break;
            }
        Check();
    }
    void TuneKeys()
    {
        var parent=transform.parent.Find("KeybindsPanel");
        if(!parent || !parent.gameObject.activeInHierarchy) return;
        foreach(var s in parent.GetComponentsInChildren<ScrollRect>(true))
        {
            if(!speeds.ContainsKey(s)) speeds.Add(s,s.scrollSensitivity);
            s.scrollSensitivity=38;
            var bar=s.verticalScrollbar;
            if(bar && bar.handleRect && bar.handleRect.TryGetComponent<Image>(out var image))
            {
                if(!colors.ContainsKey(image)) colors.Add(image,image.color);
                image.color=new Color32(255,90,31,255);
            }
        }
    }
    internal void Check()
    {
        bool keys=keyPanel && keyPanel.gameObject.activeInHierarchy;
        if(keyBackdrop && keyBackdrop.activeSelf!=keys) keyBackdrop.SetActive(keys);
        bool any=false;
        foreach(var p in panels) if(p && p.activeInHierarchy){any=true;break;}
        if(any==hidden) return;
        hidden=any;
        if(any) TuneKeys();
        modal?.Invoke(any);
    }
    void LateUpdate()=>Check();
    void OnDisable()
    {
        if(keyBackdrop) keyBackdrop.SetActive(false);
        if(corner) corner.SetActive(true);
        corner=null;
        foreach(var pair in speeds) if(pair.Key) pair.Key.scrollSensitivity=pair.Value;
        foreach(var pair in colors) if(pair.Key) pair.Key.color=pair.Value;
        speeds.Clear();
        colors.Clear();
        if(hidden && transform.parent && !transform.parent.gameObject.activeInHierarchy) modal?.Invoke(false);
        hidden=false;
    }
}

public sealed partial class Plugin
{
    // Unity lists the Windows primary display first. Never select by resolution:
    // two identical monitors may have the same size.
    readonly List<DisplayInfo> windowDisplays=new();
    Coroutine placement;

    void PinPrimary()
    {
        if(Application.platform!=RuntimePlatform.WindowsPlayer || !isActiveAndEnabled) return;
        if(placement!=null) StopCoroutine(placement);
        placement=StartCoroutine(PlaceWindow());
    }
    System.Collections.IEnumerator PlaceWindow()
    {
        for(int i=0;i<3;i++)
        {
            yield return null;
            windowDisplays.Clear();
            Screen.GetDisplayLayout(windowDisplays);
            if(windowDisplays.Count>0 && (!Screen.mainWindowDisplayInfo.Equals(windowDisplays[0]) ||
               (Screen.fullScreen && Screen.mainWindowPosition!=Vector2Int.zero)))
                yield return Screen.MoveMainWindowTo(windowDisplays[0],Vector2Int.zero);
            yield return new WaitForSecondsRealtime(.25f);
        }
        placement=null;
    }
    void OnApplicationFocus(bool focused){if(focused) PinPrimary();}
}
