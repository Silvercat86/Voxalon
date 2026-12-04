using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>uGUI implementation for the reusable primitive contract. Game data and actions are callbacks.</summary>
public sealed partial class ClientGameUiService
{
    /// <summary>Unity-specific escape hatch for custom controls hosted by the shared UI runtime.</summary>
    public GameObject CreateNativeElement(Transform parent, string id, params Type[] components)
    {
        if (!(parent is RectTransform rectParent))
            throw new ArgumentException("Native UI parent must be a RectTransform", nameof(parent));
        ValidateParent(rectParent, id);
        components = components ?? Array.Empty<Type>();
        var componentTypes = new Type[components.Length + 1];
        componentTypes[0] = typeof(RectTransform);
        for (int i = 0; i < components.Length; i++)
        {
            Type component = components[i];
            if (component == null || !typeof(Component).IsAssignableFrom(component) ||
                typeof(Transform).IsAssignableFrom(component))
                throw new ArgumentException("Native UI elements can only add non-Transform components", nameof(components));
            componentTypes[i + 1] = component;
        }
        var element = new GameObject(id, componentTypes);
        element.transform.SetParent(parent, false);
        return element;
    }

    private sealed class PrimitiveHandle : IClientGameUiPrimitive
    {
        private ClientGameUiService owner;
        private GameObject root;
        private TMP_Text text;
        private Image image;
        private Slider slider;
        private TMP_InputField input;
        private readonly RectTransform content;
        private readonly Action<float> changed;
        public string Id { get; }
        public string Kind { get; }
        public GameObject Root => root;
        public IClientGameUiContainer Container => root != null ? new UguiClientGameUiContainer(content != null ? content : root.transform as RectTransform) : null;
        public PrimitiveHandle(ClientGameUiService owner, GameObject root, string id, string kind,
            TMP_Text text, Image image, Slider slider, TMP_InputField input, RectTransform content, Action<float> changed)
        { this.owner=owner; this.root=root; Id=id; Kind=kind; this.text=text; this.image=image; this.slider=slider; this.input=input; this.content=content; this.changed=changed; }
        public void SetVisible(bool visible) { if(root!=null) root.SetActive(visible); }
        public void SetText(string value) { if(input!=null)input.SetTextWithoutNotify(value??string.Empty);else if(text!=null) text.text=value??string.Empty; }
        public void SetEnabled(bool enabled){if(root==null)return;foreach(Selectable selectable in root.GetComponentsInChildren<Selectable>(true))selectable.interactable=enabled;}
        public void SetValue(float value)
        {
            if(slider!=null) slider.SetValueWithoutNotify(Mathf.Clamp(value,slider.minValue,slider.maxValue));
            else if(root!=null) root.SendMessage("SetValue",value,SendMessageOptions.DontRequireReceiver);
        }
        public void Dispose()
        {
            if(owner==null)return;
            if(slider!=null && changed!=null) slider.onValueChanged.RemoveListener(changed.Invoke);
            if(root!=null) owner.DestroyOwned(root);
            owner=null; root=null;
        }
    }

    public IClientGameUiPrimitive CreatePrimitive(IClientGameUiContainer parent, ClientGameUiPrimitiveOptions o)
    {
        if(o==null) throw new ArgumentNullException(nameof(o));
        RectTransform p=RequireUguiParent(parent); ValidateParent(p,o.Id);
        if(string.IsNullOrWhiteSpace(o.Kind)) throw new ArgumentException("Primitive kind required",nameof(o));
        GameObject go=new GameObject(o.Id,typeof(RectTransform)); RectTransform r=(RectTransform)go.transform;
        r.SetParent(p,false); r.anchorMin=r.anchorMax=r.pivot=new Vector2(.5f,.5f); r.anchoredPosition=o.Position; r.sizeDelta=o.Size;
        TMP_Text label=null; Image graphic=null; Slider slider=null; TMP_InputField inputField=null; RectTransform contentRoot=null; Action<float> sliderAction=null;
        Color bg=o.Background; Vector2 size=o.Size;
        switch(o.Kind)
        {
            case "panel": case "divider": case "badge": case "notification": case "avatar": case "section": case "image": case "filled_image": case "progress": case "stat_icons": case "compass": case "item_icon": case "item_slot": case "hotkey_hint":
                graphic=go.AddComponent<Image>(); graphic.color=o.Kind=="divider"?o.Color:bg; graphic.sprite=o.Sprite; graphic.preserveAspect=true; graphic.raycastTarget=false; break;
            case "text": case "timer": case "distance":
                label=MakeText(r,"Text",o.Text,o.FontSize,o.Color); break;
            case "button":
                graphic=go.AddComponent<Image>(); graphic.color=bg; var b=go.AddComponent<Button>(); b.targetGraphic=graphic; if(o.Clicked!=null)b.onClick.AddListener(()=>o.Clicked());
                label=MakeText(r,"Label",o.Text,o.FontSize,o.Color); break;
            case "input":
                graphic=go.AddComponent<Image>(); graphic.color=bg; var input=go.AddComponent<TMP_InputField>();inputField=input;
                label=MakeText(r,"Value",o.Text,o.FontSize,o.Color); var placeholder=MakeText(r,"Placeholder",o.Placeholder,o.FontSize,new Color(.7f,.7f,.7f));
                input.textComponent=(TextMeshProUGUI)label; input.placeholder=(TextMeshProUGUI)placeholder; input.characterLimit=Mathf.Max(0,o.MaxLength);
                input.lineType=TMP_InputField.LineType.SingleLine;
                input.onValueChanged.AddListener(v=>o.Changed?.Invoke(v)); input.onSubmit.AddListener(v=>o.Submitted?.Invoke(v)); break;
            case "scroll":
                graphic=go.AddComponent<Image>(); graphic.color=bg; graphic.raycastTarget=true; var view=new GameObject("Viewport",typeof(RectTransform),typeof(CanvasRenderer),typeof(Image),typeof(RectMask2D));
                RectTransform vr=(RectTransform)view.transform; vr.SetParent(r,false); Stretch(vr); view.GetComponent<Image>().color=new Color(1,1,1,.001f);
                var content=new GameObject("Content",typeof(RectTransform),typeof(VerticalLayoutGroup),typeof(ContentSizeFitter)); RectTransform cr=(RectTransform)content.transform; cr.SetParent(vr,false); cr.anchorMin=new Vector2(0,1);cr.anchorMax=new Vector2(1,1);cr.pivot=new Vector2(.5f,1);
                var scrollLayout=content.GetComponent<VerticalLayoutGroup>();scrollLayout.spacing=o.Spacing;scrollLayout.padding=new RectOffset((int)o.Padding,(int)o.Padding,(int)o.Padding,(int)o.Padding);scrollLayout.childControlWidth=false;scrollLayout.childControlHeight=false;
                content.GetComponent<ContentSizeFitter>().verticalFit=ContentSizeFitter.FitMode.PreferredSize; var sr=go.AddComponent<ScrollRect>();sr.viewport=vr;sr.content=cr;sr.horizontal=o.Horizontal;sr.vertical=true;contentRoot=cr; break;
            case "slider":
                graphic=go.AddComponent<Image>();graphic.color=bg; var fill=ChildImage(r,"Fill",o.Accent);Stretch(fill.rectTransform);
                Image thumb=ChildImage(r,"Handle",o.Color);thumb.rectTransform.anchorMin=thumb.rectTransform.anchorMax=thumb.rectTransform.pivot=new Vector2(.5f,.5f);thumb.rectTransform.sizeDelta=new Vector2(Mathf.Min(o.Size.y,24f),Mathf.Min(o.Size.y,24f));
                slider=go.AddComponent<Slider>();slider.fillRect=fill.rectTransform;slider.handleRect=thumb.rectTransform;slider.targetGraphic=thumb;slider.minValue=o.Minimum;slider.maxValue=Mathf.Max(o.Minimum+.001f,o.Maximum);slider.wholeNumbers=o.WholeNumbers;slider.value=Mathf.Clamp(o.Value,slider.minValue,slider.maxValue);slider.interactable=o.Enabled;sliderAction=o.ValueChanged;if(sliderAction!=null)slider.onValueChanged.AddListener(sliderAction.Invoke); break;
            case "toggle":
                graphic=go.AddComponent<Image>();graphic.color=bg; var toggle=go.AddComponent<Toggle>();toggle.targetGraphic=graphic; var mark=ChildImage(r,"Check",o.Accent);toggle.graphic=mark;toggle.isOn=o.Value>0;toggle.interactable=o.Enabled;toggle.onValueChanged.AddListener(v=>o.Changed?.Invoke(v?"true":"false"));label=MakeText(r,"Label",o.Text,o.FontSize,o.Color);break;
            case "tabs":
                BuildOptions(r,o,false); break;
            case "dropdown":
                BuildOptions(r,o,true); break;
            case "stepper":
                BuildStepper(r,o); break;
            case "group": case "list": case "grid": case "row": case "spacer":
                if(o.Kind=="list"||o.Kind=="row"){HorizontalOrVerticalLayoutGroup layout=o.Kind=="list"?(HorizontalOrVerticalLayoutGroup)go.AddComponent<VerticalLayoutGroup>():go.AddComponent<HorizontalLayoutGroup>();layout.spacing=o.Spacing;layout.padding=new RectOffset((int)o.Padding,(int)o.Padding,(int)o.Padding,(int)o.Padding);layout.childControlWidth=false;layout.childControlHeight=false;layout.childForceExpandWidth=false;layout.childForceExpandHeight=false;}
                else if(o.Kind=="grid"){var grid=go.AddComponent<GridLayoutGroup>();grid.constraint=GridLayoutGroup.Constraint.FixedColumnCount;grid.constraintCount=Mathf.Max(1,o.Columns);grid.cellSize=new Vector2(Mathf.Max(1,(o.Size.x-o.Spacing*(grid.constraintCount-1))/grid.constraintCount),Mathf.Max(1,(o.Size.x-o.Spacing*(grid.constraintCount-1))/grid.constraintCount));grid.spacing=Vector2.one*o.Spacing;}
                break;
            default: DestroyOwned(go); throw new ArgumentException("Unknown UI primitive: "+o.Kind,nameof(o));
        }
        if(o.Kind=="stat_icons")
        { int n=Mathf.Clamp(o.Columns,1,20); float w=size.x/n;Image[] icons=new Image[n]; for(int i=0;i<n;i++){Image icon=ChildImage(r,"Icon"+i,o.Color);icon.sprite=o.EmptySprite!=null?o.EmptySprite:o.Sprite;icon.preserveAspect=true;RectTransform ir=icon.rectTransform;ir.anchorMin=new Vector2(0,0);ir.anchorMax=new Vector2(0,1);ir.pivot=new Vector2(0,0);ir.anchoredPosition=new Vector2(i*w,0);ir.sizeDelta=new Vector2(w,0);icons[i]=icon;}go.AddComponent<ClientGameUiStatVisual>().Configure(icons,o.EmptySprite,o.FilledSprite,o.HalfSprite,o.Minimum,o.Maximum);go.GetComponent<ClientGameUiStatVisual>().SetValue(o.Value); }
        if(o.Kind=="filled_image" && graphic!=null){graphic.type=Image.Type.Filled;graphic.sprite=o.FilledSprite!=null?o.FilledSprite:o.Sprite;graphic.fillAmount=Mathf.Clamp01(o.Value);string direction=o.FillDirection??string.Empty;graphic.fillMethod=direction.Contains("top")||direction.Contains("bottom")?Image.FillMethod.Vertical:Image.FillMethod.Horizontal;graphic.fillOrigin=direction=="right_to_left"||direction=="top_to_bottom"?1:0;}
        if(o.Kind=="progress" && graphic!=null){Image f=ChildImage(r,"Fill",o.Accent);f.type=Image.Type.Filled;f.fillMethod=Image.FillMethod.Horizontal;f.fillAmount=Mathf.Clamp01(o.Value);go.AddComponent<ClientGameUiValueVisual>().Configure(f);}
        if(o.Kind=="item_slot") go.AddComponent<ClientGameUiDragSlot>().Configure(o.DragPayload,o.Dropped);
        if(o.Kind=="hotkey_hint")
        {
            Image fill=ChildImage(r,"Fill",o.Background);Stretch(fill.rectTransform);
            fill.rectTransform.offsetMin=Vector2.one*2f;fill.rectTransform.offsetMax=Vector2.one*-2f;
            label=MakeText(r,"Glyph",o.Text,o.FontSize,o.Color);go.AddComponent<ClientGameUiHint>().Configure(o.Text,o.Tooltip,o.Color,o.Background);
        }
        if(o.Kind=="compass")go.AddComponent<ClientGameUiRotationVisual>();
        if(o.Kind=="badge"||o.Kind=="notification"||o.Kind=="avatar"){label=MakeText(r,"Label",o.Kind=="avatar"&&string.IsNullOrEmpty(o.Text)?"?":o.Text,o.FontSize,o.Color);}
        if(o.Kind=="section")label=MakeText(r,"Heading",o.Text,o.FontSize,o.Color);
        if(o.Kind=="notification"&&o.Value>0)go.AddComponent<ClientGameUiTimedVisibility>().Configure(o.Value);
        if(o.ReadText!=null && o.SubscribeText!=null && o.UnsubscribeText!=null && label!=null){Action update=()=>{if(label!=null)label.text=o.ReadText()??string.Empty;};o.SubscribeText(update);update();go.AddComponent<ClientGameUiSubscription>().Configure(()=>o.UnsubscribeText(update));}
        if(o.ReadValue!=null && o.SubscribeValue!=null && o.UnsubscribeValue!=null){Action update=()=>{float v=o.ReadValue();if(slider!=null)slider.SetValueWithoutNotify(v);else if(graphic!=null&&graphic.type==Image.Type.Filled)graphic.fillAmount=Mathf.Clamp01(v);else go.SendMessage("SetValue",v,SendMessageOptions.DontRequireReceiver);};o.SubscribeValue(update);update();go.AddComponent<ClientGameUiSubscription>().Configure(()=>o.UnsubscribeValue(update));}
        go.SetActive(o.Visible);return new PrimitiveHandle(this,go,o.Id,o.Kind,label,graphic,slider,inputField,contentRoot,sliderAction);
    }
    private static TMP_Text MakeText(Transform parent,string id,string value,float size,Color color)
    {var g=new GameObject(id,typeof(RectTransform),typeof(CanvasRenderer),typeof(TextMeshProUGUI));var r=(RectTransform)g.transform;r.SetParent(parent,false);Stretch(r);var t=g.GetComponent<TMP_Text>();t.text=value??"";t.fontSize=Mathf.Max(1,size);t.color=color;t.alignment=TextAlignmentOptions.Center;t.raycastTarget=false;return t;}
    private static Image ChildImage(RectTransform parent,string id,Color color)
    {var g=new GameObject(id,typeof(RectTransform),typeof(CanvasRenderer),typeof(Image));var r=(RectTransform)g.transform;r.SetParent(parent,false);var i=g.GetComponent<Image>();i.color=color;i.raycastTarget=false;return i;}
    private static void Stretch(RectTransform r){r.anchorMin=Vector2.zero;r.anchorMax=Vector2.one;r.offsetMin=r.offsetMax=Vector2.zero;}
    private static void BuildOptions(RectTransform root,ClientGameUiPrimitiveOptions o,bool dropdown)
    {
        if(dropdown){Button open=ChildButton(root,"Open",o.Text,o.Background,o.FontSize,()=>{Transform popupTransform=root.Find("Popup");if(popupTransform!=null)popupTransform.gameObject.SetActive(!popupTransform.gameObject.activeSelf);});
            RectTransform popup=NewRect(root,"Popup",new Vector2(0,-o.Size.y),new Vector2(o.Size.x,Mathf.Max(1,o.Options.Length)*o.Size.y),o.Background);
            TMP_Text openerLabel=open.GetComponentInChildren<TMP_Text>();
            for(int i=0;i<o.Options.Length;i++){int captured=i;ChildButton(popup,"Option"+i,o.Options[i],o.Background,o.FontSize,()=>{o.SelectedIndex=captured;if(openerLabel!=null)openerLabel.text=o.Options[captured]+" ▾";o.Changed?.Invoke(o.Options[captured]);popup.gameObject.SetActive(false);});}
            popup.gameObject.SetActive(false);open.transform.SetAsLastSibling();return;}
        int count=Mathf.Max(1,o.Options.Length);float width=o.Size.x/count;
        for(int i=0;i<count;i++){int captured=i;ChildButton(root,"Tab"+i,i<o.Options.Length?o.Options[i]:o.Text,o.Background,o.FontSize,()=>o.Changed?.Invoke(o.Options[captured]),new Vector2(i*width,0),new Vector2(width,o.Size.y));}
    }
    private static void BuildStepper(RectTransform root,ClientGameUiPrimitiveOptions o)
    {
        float w=Mathf.Min(o.Size.y,o.Size.x*.25f); ChildButton(root,"Minus","−",o.Background,o.FontSize,()=>root.GetComponent<ClientGameUiStepperVisual>()?.Step(-1),Vector2.zero,new Vector2(w,o.Size.y));
        TMP_Text value=MakeText(root,"Value",o.Text+" "+o.Value.ToString("G"),o.FontSize,o.Color);value.rectTransform.anchorMin=new Vector2(0,0);value.rectTransform.anchorMax=new Vector2(1,1);value.rectTransform.offsetMin=new Vector2(w,0);value.rectTransform.offsetMax=new Vector2(-w,0);root.gameObject.AddComponent<ClientGameUiStepperVisual>().Configure(value,o.Text,o.Value,o.Minimum,o.Maximum,o.Step,o.ValueChanged);
        ChildButton(root,"Plus","+",o.Background,o.FontSize,()=>root.GetComponent<ClientGameUiStepperVisual>()?.Step(1),new Vector2(o.Size.x-w,0),new Vector2(w,o.Size.y));
    }
    private static Button ChildButton(RectTransform parent,string id,string text,Color color,float font,Action click,Vector2? pos=null,Vector2? size=null)
    {GameObject g=new GameObject(id,typeof(RectTransform),typeof(CanvasRenderer),typeof(Image),typeof(Button));RectTransform r=(RectTransform)g.transform;r.SetParent(parent,false);r.anchorMin=r.anchorMax=r.pivot=new Vector2(0,1);r.anchoredPosition=pos??Vector2.zero;r.sizeDelta=size??parent.sizeDelta;Image im=g.GetComponent<Image>();im.color=color;Button b=g.GetComponent<Button>();b.targetGraphic=im;if(click!=null)b.onClick.AddListener(()=>click());TMP_Text t=MakeText(r,"Label",text,font,Color.white);return b;}
    private static RectTransform NewRect(RectTransform parent,string id,Vector2 pos,Vector2 size,Color color)
    {GameObject g=new GameObject(id,typeof(RectTransform),typeof(CanvasRenderer),typeof(Image));RectTransform r=(RectTransform)g.transform;r.SetParent(parent,false);r.anchorMin=r.anchorMax=r.pivot=new Vector2(0,1);r.anchoredPosition=pos;r.sizeDelta=size;g.GetComponent<Image>().color=color;return r;}
}

public sealed class ClientGameUiSubscription : MonoBehaviour
{ private Action release; public void Configure(Action releaseAction)=>release=releaseAction; private void OnDestroy(){release?.Invoke();release=null;} }

/// <summary>Generic drag/drop slot. Payload semantics and acceptance rules belong to the consuming game.</summary>
public sealed class ClientGameUiDragSlot : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IDropHandler
{
    public event Action<object> DragStarted, DragEnded, Dropped;
    private static object activePayload; private Func<object> readPayload; private Action<object> drop;
    public void Configure(Func<object> payloadProvider,Action<object> dropHandler){readPayload=payloadProvider;drop=dropHandler;}
    public void OnBeginDrag(PointerEventData e){activePayload=readPayload?.Invoke();DragStarted?.Invoke(activePayload);}
    public void OnDrag(PointerEventData e){}
    public void OnDrop(PointerEventData e){if(activePayload!=null){drop?.Invoke(activePayload);Dropped?.Invoke(activePayload);}}
    public void OnEndDrag(PointerEventData e){DragEnded?.Invoke(activePayload);activePayload=null;}
}

public sealed class ClientGameUiValueVisual : MonoBehaviour
{ private Image fill; public void Configure(Image image)=>fill=image; public void SetValue(float value){if(fill!=null)fill.fillAmount=Mathf.Clamp01(value);} }
public sealed class ClientGameUiStepperVisual : MonoBehaviour
{private TMP_Text label;private string prefix;private float value,min,max,step;private Action<float> changed;public void Configure(TMP_Text text,string prefix,float initial,float minimum,float maximum,float stepSize,Action<float> handler){label=text;this.prefix=prefix;value=initial;min=minimum;max=maximum;step=stepSize;changed=handler;}public void SetValue(float next){value=Mathf.Clamp(next,min,max);if(label!=null)label.text=prefix+" "+value.ToString("G");}public void Step(int direction){SetValue(value+step*direction);changed?.Invoke(value);}}
public sealed class ClientGameUiRotationVisual : MonoBehaviour
{ public void SetValue(float degrees){transform.localRotation=Quaternion.Euler(0,0,degrees);} }
public sealed class ClientGameUiStatVisual : MonoBehaviour
{private Image[] icons;private Sprite empty,full,half;private float min,max;public void Configure(Image[] views,Sprite emptySprite,Sprite fullSprite,Sprite halfSprite,float minimum,float maximum){icons=views;empty=emptySprite;full=fullSprite;half=halfSprite;min=minimum;max=maximum;}public void SetValue(float value){if(icons==null)return;float n=Mathf.Clamp(value-min,0,Mathf.Max(0,max-min));for(int i=0;i<icons.Length;i++){float left=n-i;icons[i].sprite=left>=1?full:left>=.5f&&half!=null?half:empty??full;icons[i].color=left>0||empty!=null?Color.white:new Color(1,1,1,.25f);}}}
public sealed class ClientGameUiTimedVisibility : MonoBehaviour
{private float deadline;public void Configure(float seconds)=>deadline=Time.unscaledTime+Mathf.Max(0,seconds);private void Update(){if(deadline>0&&Time.unscaledTime>=deadline)gameObject.SetActive(false);}}

public sealed class ClientGameUiHint : MonoBehaviour,IPointerEnterHandler,IPointerExitHandler
{ private string title,body;private Color color,background;private GameObject tip;
  public void Configure(string title,string body,Color color,Color background){this.title=title;this.body=body;this.color=color;this.background=background;}
  public void OnPointerEnter(PointerEventData e){if(string.IsNullOrEmpty(body))return; if(tip==null){tip=new GameObject("Tooltip",typeof(RectTransform),typeof(CanvasRenderer),typeof(Image));tip.transform.SetParent(transform,false);var r=(RectTransform)tip.transform;r.anchorMin=r.anchorMax=new Vector2(1,1);r.pivot=new Vector2(0,1);r.anchoredPosition=Vector2.zero;r.sizeDelta=new Vector2(240,72);tip.GetComponent<Image>().color=background;var t=new GameObject("Text",typeof(RectTransform),typeof(CanvasRenderer),typeof(TextMeshProUGUI));var tr=(RectTransform)t.transform;tr.SetParent(r,false);tr.anchorMin=Vector2.zero;tr.anchorMax=Vector2.one;tr.offsetMin=tr.offsetMax=new Vector2(6,-6);var label=t.GetComponent<TMP_Text>();label.color=color;label.text=string.IsNullOrEmpty(title)?body:title+"\n"+body;}tip.SetActive(true);}
  public void OnPointerExit(PointerEventData e){if(tip!=null)tip.SetActive(false);}
}
