using TMPro;
using UnityEngine;

internal sealed class AMDKitchenLayout
{
    const float PanWidth = 2.4f;
    internal static readonly Vector3[] PantryPositions = new Vector3[12];
    static readonly Color Ink = new(0.055f, 0.075f, 0.07f);
    static readonly string[,] Names =
    {
        { "Maple Syrup", "Black Tea", "Granola", "Honey" },
        { "Daily Vitamins", "Fish Oil", "Multivitamin", "Calcium" },
        { "Rolled Oats", "Green Tea", "Rice", "Pasta" },
    };

    internal static readonly string[][] CardForms =
    {
        new[] { "The kettle is on.", "Call Anna after lunch today.", "Buy milk and two lemons.",
            "The bus leaves at ten past four.", "Water the plants on Sunday.", "Keep the receipt in the drawer." },
        new[] { "The mug is warm.", "Tell Nora after dinner today.", "Buy bread and two apples.",
            "The train leaves at ten past six.", "Wash the dishes on Monday.", "Keep the tickets in the drawer." },
        new[] { "The lamp is on.", "Call Emma before dinner today.", "Buy rice and two oranges.",
            "The ferry leaves at ten past nine.", "Feed the cat on Friday.", "Keep the invoice in the drawer." },
    };
    internal static readonly float[] CapHeights = { .035f, .024f, .017f, .012f, .009f, .006f };
    internal readonly AMDKitchenItem[] Pantry = new AMDKitchenItem[12];
    internal readonly Transform Guide, Tray, Card, StandingMat;
    internal readonly TMP_Text DoseLabel;
    internal readonly AMDKitchenItem Bottle;
    internal readonly BoxCollider[] Answers = new BoxCollider[4];
    readonly Transform[] answerFaces = new Transform[4];
    internal readonly Renderer[] AnswerPlates = new Renderer[4];
    readonly float[] lift = new float[4];

    internal void AnimateAnswers(int selected, float dt)
    {
        for (int i = 0; i < answerFaces.Length; i++)
        {
            float goal = selected == i+1 ? 1f : 0f;
            if (lift[i] == goal) continue;
            lift[i] = Mathf.MoveTowards(lift[i],goal,dt/.14f);
            float t = Mathf.SmoothStep(0,1,lift[i]);
            answerFaces[i].localPosition = new Vector3(-.018f,.042f,0)*t;
            answerFaces[i].localScale = Vector3.one*(1f+.08f*t);
        }
    }

    readonly Renderer[] trayRim = new Renderer[4];
    readonly Renderer traySign;
    readonly TMP_Text trayLabel;
    Material litRim;
    internal readonly TMP_Text Prompt, Status, ZoomBadge;
    readonly TMP_Text readPrompt;
    internal readonly Transform Magnifier;
    /// <summary>Quad that shows the live magnified camera view.</summary>
    internal readonly Renderer MagnifierImage;
    internal readonly TMP_Text Magnified;
    // The magnifier is sized in degrees and always sits this far from the head (#20), so it never shrinks.
    internal const float MagnifierDistance = 1f;
    internal const float MagnifierWidthDeg = 36f, MagnifierHeightDeg = 18f;
    static float Span(float degrees) => 2f * MagnifierDistance * Mathf.Tan(degrees * .5f * Mathf.Deg2Rad);
    const float MagnifierBorder = .014f, MagnifierBadgeStrip = .046f;
    internal static readonly Vector2 MagnifierImageSize = new(Span(MagnifierWidthDeg), Span(MagnifierHeightDeg));
    internal static readonly Vector2 MagnifierSize = new(
        MagnifierImageSize.x + 2f * MagnifierBorder, MagnifierImageSize.y + 2f * MagnifierBorder + MagnifierBadgeStrip);
    internal readonly TMP_Text[] CardRows = new TMP_Text[6];

    readonly Material plaster, oak, sage, paper, glass, dark, accent;
    readonly TMP_FontAsset font;
    readonly Transform root;
    readonly bool editorPreview;
    readonly Quaternion facesRight = Quaternion.Euler(0, -90, 0);
    readonly Quaternion facesLeft = Quaternion.Euler(0, 90, 0);

    internal AMDKitchenLayout(Transform root, TMP_FontAsset font, Material plaster, Material oak, Material sage,
        Material paper, Material glass, Material dark, Material accent, bool editorPreview = false)
    {
        this.font = font;
        this.plaster = plaster;
        this.oak = oak;
        this.sage = sage;
        this.paper = paper;
        this.glass = glass;
        this.dark = dark;
        this.accent = accent;
        this.root = root;
        this.editorPreview = editorPreview;

        Cube("Oak floor", new Vector3(0,-.055f,0), new Vector3(4,.11f,4), oak, solid:true);
        Cube("Window wall", new Vector3(0,1.35f,2), new Vector3(4,2.7f,.10f), plaster, solid:true);
        Cube("Guide wall", new Vector3(-2,1.35f,0), new Vector3(.10f,2.7f,4), plaster, solid:true);
        Cube("Reading wall", new Vector3(2,1.35f,0), new Vector3(.10f,2.7f,4), plaster, solid:true);
        Cube("Rear wall", new Vector3(0,1.35f,-2), new Vector3(4,2.7f,.10f), plaster, solid:true);
        Cube("Ceiling", new Vector3(0,2.73f,0), new Vector3(4,.10f,4), plaster);
        Cube("Frosted window", new Vector3(0,2.23f,1.939f), new Vector3(2.45f,.54f,.025f), glass);
        foreach (float x in new[] { -1.23f, -.41f, .41f, 1.23f })
            Cube("Window mullion", new Vector3(x,2.23f,1.915f), new Vector3(.025f,.56f,.04f), dark);
        Cube("Window reveal", new Vector3(0,1.95f,1.90f), new Vector3(2.49f,.032f,.09f), oak);
        StandingMat = Piece(PrimitiveType.Cylinder, "Standing mat", new Vector3(0,.005f,0), new Vector3(.8f,.005f,.8f), dark);
        Piece(PrimitiveType.Cylinder, "Ceiling diffuser", new Vector3(0,2.65f,.3f), new Vector3(.41f,.025f,.41f), paper);
        Light lamp = new GameObject("Warm ceiling lamp").AddComponent<Light>();
        lamp.transform.SetParent(root, false);
        lamp.transform.position = new Vector3(0,2.58f,.3f);
        lamp.type = LightType.Point;
        lamp.color = new Color(1,.84f,.66f);
        lamp.intensity = 1.3f;
        lamp.range = 5f;

        Guide = Cube("Controller guide", new Vector3(-1.92f,1.47f,.58f), new Vector3(1.12f,.90f,.055f), paper, rotation: facesRight);
        Guide.GetComponent<Renderer>().enabled = false;
        AddControllerGuide();
        AddAmsler();

        Cube("Pantry cabinet", new Vector3(0,.44f,1.71f), new Vector3(PanWidth,.88f,.47f), sage, solid:true);
        Cube("Pantry worktop", new Vector3(0,.90f,1.59f), new Vector3(PanWidth,.04f,.62f), oak, solid:true);
        foreach (float y in new[] { 1.19f, 1.59f })
            Cube("Open shelf", new Vector3(0,y,1.73f), new Vector3(PanWidth,.036f,.36f), oak);
        for (int row = 0; row < 3; row++)
        for (int column = 0; column < 4; column++)
        {
            string name = Names[row,column];
            float y = new[] { .92f,1.21f,1.61f }[row];
            bool round = name is "Maple Syrup" or "Honey" or "Fish Oil" or "Calcium";
            int slot = row * 4 + column;
            var position = new Vector3(-.9f+.6f*column,y,1.72f);
            PantryPositions[slot] = position;
            Pantry[slot] = CreatePack(name, position,
                Quaternion.identity, round, new[] { sage, accent, oak, plaster }[(row + column) % 4]);
        }
        Tray = Cube("Return tray", new Vector3(0,.94f,1.40f), new Vector3(.46f,.038f,.29f), accent, solid:true);
        for (int index = 0; index < 2; index++)
        {
            float side = index == 0 ? -1f : 1f;
            trayRim[index * 2] = Cube("Tray long rim", new Vector3(0,.970f,1.40f + side*.14f),
                new Vector3(.46f,.026f,.018f), dark).GetComponent<Renderer>();
            trayRim[index * 2 + 1] = Cube("Tray short rim", new Vector3(side*.22f,.970f,1.40f),
                new Vector3(.018f,.026f,.27f), dark).GetComponent<Renderer>();
        }
        traySign = Cube("Drop sign", new Vector3(0,.948f,1.242f), new Vector3(.46f,.052f,.008f),dark).GetComponent<Renderer>();
        trayLabel = Text("Tray label", "DROP HERE", new Vector3(0,.948f,1.236f), .45f,.05f,.024f, Quaternion.identity,Color.white);
        AddCounterDetails();
        Text("Find station title", "PANTRY", new Vector3(0,1.90f,1.61f), 1.4f,.11f,.052f, Quaternion.identity);
        Prompt = Text("Current task", "", new Vector3(0,2.52f,1.89f),
            3.1f,.20f,.043f, Quaternion.identity);
        Status = Text("Task status", "", new Vector3(0,.76f,1.471f),
            2.27f,.15f,.025f, Quaternion.identity, Color.white);

        Cube("Reading cabinet", new Vector3(1.73f,.44f,0), new Vector3(.49f,.88f,1.85f), sage, solid:true);
        Cube("Reading worktop", new Vector3(1.66f,.90f,0), new Vector3(.58f,.04f,1.85f), oak, solid:true);
        Text("Read station title", "READING COUNTER", new Vector3(1.935f,1.95f,0), 1.35f,.14f,.060f, facesLeft);
        Text("Read station entry", "BOTTLE LABEL", new Vector3(1.935f,1.79f,0), 1.38f,.16f,.026f, facesLeft);
        readPrompt = Text("Reading task prompt", "", new Vector3(1.927f,2.31f,0), 1.78f,.30f,.034f, facesLeft);
        readPrompt.textWrappingMode = TextWrappingModes.Normal;
        var cardRotation = Quaternion.Euler(0,180,0);
        Card = Cube("Graded reading card", new Vector3(0,1.43f,-1.89f), new Vector3(.54f,.40f,.023f), paper, solid:true, rotation: cardRotation);
        for (int row = 0; row < CardRows.Length; row++)
        {
            var local = new Vector3(0,.132f-row*.052f,-.014f);
            CardRows[row] = Text("Reading row " + (row+1), CardForms[0][row], Card.position+cardRotation*local,
                .51f,.047f, CapHeights[row], cardRotation, Color.black);
        }

        Text("Start area reference", "START  /  READING CHECK", new Vector3(0,1.76f,-1.89f),
            1.1f,.12f,.033f,cardRotation);
        var bottle = new GameObject("Dose bottle").transform;
        bottle.SetParent(root, false);
        bottle.localPosition = new Vector3(1.66f,1.09f,0);
        if (!editorPreview)
        {
            var collider = bottle.gameObject.AddComponent<BoxCollider>();
            collider.size = new Vector3(.34f,.40f,.34f);
            Bottle = bottle.gameObject.AddComponent<AMDKitchenItem>();
        }
        // Wider bottle so the larger two-line back label fits (#20: cap height 0.013 -> 0.026 m).
        Piece(PrimitiveType.Cylinder,"Medicine bottle",Vector3.zero,new Vector3(.32f,.17f,.32f),sage,bottle);
        Piece(PrimitiveType.Cylinder,"Bottle cap",Vector3.up*.18f,new Vector3(.25f,.035f,.25f),dark,bottle);
        Vector3 back = Vector3.left*.157f;
        Cube("Bottle back label",back,new Vector3(.30f,.15f,.018f),paper,bottle,rotation:facesLeft);
        DoseLabel = Text("Dosage","Take 1 tablet\ndaily",back + Vector3.left*.012f,.29f,.14f,.026f,facesLeft,Color.black,bottle);
        Bottle?.SetLabel(DoseLabel);
        for (int i = 0; i < Answers.Length; i++)
        {
            Vector3 position = new(1.42f,.99f,.48f-i*.32f);
            // Keep the hit area stationary across the full travel of the face.
            var slot = new GameObject("Dose answer " + (i+1)).transform;
            slot.SetParent(root,false);
            slot.localPosition = position;
            if (!editorPreview)
            {
                Answers[i] = slot.gameObject.AddComponent<BoxCollider>();
                Answers[i].center = new Vector3(0,.021f,0);
                Answers[i].size = new Vector3(.04f,.19f,.26f);
            }
            var face = answerFaces[i] = new GameObject("Moving answer").transform;
            face.SetParent(slot,false);
            AnswerPlates[i] = Cube("Answer plate",Vector3.zero,new Vector3(.23f,.135f,.04f),
                paper,face,rotation:facesLeft).GetComponent<Renderer>();
            Text("Answer number",(i+1).ToString(),new Vector3(-.025f,.029f,0),.21f,.068f,.049f,facesLeft,Color.black,face);
            for (int p=0;p<=i;p++)
                Piece(PrimitiveType.Sphere,"Tablet icon",new Vector3(-.027f,-.036f,(p-i*.5f)*.046f),
                    new Vector3(.010f,.020f,.037f),dark,face);
        }
        // Magnifier: a card with a badge strip on top and a quad that shows a live camera view (#20, #28).
        Magnifier = new GameObject("Magnifier window").transform;
        Magnifier.SetParent(root, false);
        Cube("Magnifier card", Vector3.zero, new Vector3(MagnifierSize.x,MagnifierSize.y,.024f), dark, Magnifier);
        ZoomBadge = Text("Magnification", "2× magnifier", new Vector3(0,MagnifierSize.y*.5f-MagnifierBadgeStrip*.55f,-.015f),
            MagnifierImageSize.x,MagnifierBadgeStrip,.018f, Quaternion.identity, Color.white, parent:Magnifier);
        MagnifierImage = Piece(PrimitiveType.Quad, "Magnified view", new Vector3(0,-MagnifierBadgeStrip*.5f,-.0135f),
            new Vector3(MagnifierImageSize.x, MagnifierImageSize.y, 1f), paper, Magnifier).GetComponent<Renderer>();
        MagnifierImage.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        // Optional text view (the original magnifier): the label re-typeset large, shown on the white image area.
        Magnified = Text("Magnified content", "", new Vector3(0,-MagnifierBadgeStrip*.5f,-.015f),
            MagnifierImageSize.x*.95f, MagnifierImageSize.y*.92f, .034f, Quaternion.identity, Color.black, parent:Magnifier);
        Magnified.textWrappingMode = TextWrappingModes.Normal;
        Magnified.overflowMode = TextOverflowModes.Truncate;
        Magnified.gameObject.SetActive(false);
        Magnifier.gameObject.SetActive(false);

    }

    internal void SetGuideVisible(bool visible) => Guide.gameObject.SetActive(visible);

    internal void SetReadPrompt(bool visible, string message)
    {
        readPrompt.text = message;
        readPrompt.gameObject.SetActive(visible);
    }

    void AddCounterDetails()
    {
        Vector3 bowl = new(-.52f,.945f,1.39f);
        Piece(PrimitiveType.Cylinder, "Fruit bowl base", bowl, new Vector3(.24f,.018f,.24f), paper);
        Piece(PrimitiveType.Cylinder, "Fruit bowl rim", bowl + Vector3.up*.032f, new Vector3(.33f,.018f,.33f), paper);
        for (int fruit = 0; fruit < 4; fruit++)
        {
            float angle = fruit * Mathf.PI * .5f;
            var offset = new Vector3(Mathf.Sin(angle)*.071f,.082f,Mathf.Cos(angle)*.071f);
            Piece(PrimitiveType.Sphere, "Decorative fruit", bowl + offset, Vector3.one*.108f, fruit % 2 == 0 ? accent : sage);
        }
        Vector3 pot = new(1.70f,.985f,.78f);
        Piece(PrimitiveType.Cylinder, "Plant pot", pot, new Vector3(.135f,.065f,.135f), plaster);
        for (int leaf = 0; leaf < 6; leaf++)
        {
            float angle = leaf * 60f;
            var turn = Quaternion.Euler(0,angle,0);
            Piece(PrimitiveType.Sphere, "Decorative leaf", pot + Vector3.up*.13f + turn * new Vector3(.047f,0,0),
                new Vector3(.037f,.15f,.023f), sage, rotation:turn * Quaternion.Euler(0,0,-35f));
        }
    }

    void AddAmsler()
    {
        var center = new Vector3(-1.91f,1.47f,-.62f);
        const float Cell = .038f;
        Cube("Amsler grid paper", center, new Vector3(.80f,.80f,.04f), paper, rotation:facesRight);
        for (int index = -10; index <= 10; index++)
        {
            float offset = Cell * index;
            Cube("Amsler vertical", new Vector3(-1.887f, center.y, center.z + offset),
                new Vector3(.003f,20 * Cell,.0032f), dark);
            Cube("Amsler horizontal", new Vector3(-1.887f, center.y + offset, center.z),
                new Vector3(.003f,.0032f,20 * Cell), dark);
        }
        Piece(PrimitiveType.Sphere, "Amsler fixation dot", center + Vector3.right * .028f,
            new Vector3(.012f,.017f,.017f), dark);
        Text("Amsler grid instructions", "Amsler grid\nLook at the center dot.", new Vector3(-1.887f,.99f,-.62f),
            .8f,.13f,.029f, facesRight);
    }

    AMDKitchenItem CreatePack(string title, Vector3 basePosition, Quaternion rotation, bool round, Material package)
    {
        Vector3 size = round ? new Vector3(.12f,.17f,.12f) : new Vector3(.16f,.20f,.10f);
        var pack = new GameObject(title);
        pack.transform.SetParent(root, false);
        pack.transform.SetPositionAndRotation(basePosition + Vector3.up * size.y*.5f, rotation);
        AMDKitchenItem item = null;
        if (!editorPreview)
        {
            pack.AddComponent<BoxCollider>().size = size;
            item = pack.AddComponent<AMDKitchenItem>();
        }
        Piece(round ? PrimitiveType.Cylinder : PrimitiveType.Cube, "Package", Vector3.zero,
            round ? new Vector3(size.x, size.y*.5f,size.z) : size, package, pack.transform);
        if (round)
            Piece(PrimitiveType.Cylinder, "Cap", Vector3.up*(size.y*.5f-.007f),
                new Vector3(size.x*1.02f,.013f,size.z*1.02f), sage, pack.transform);
        Cube("Paper label", new Vector3(0,0,-size.z*.5f-.001f), new Vector3(size.x*.97f, size.y*.69f, .003f), paper, pack.transform);
        var front = Text("Front label", title.Replace(" ", "\n"), new Vector3(0,0,-size.z*.5f-.004f),
            size.x*1.025f,size.y*.74f,title is "Multivitamin" or "Calcium" ? .017f : .023f, Quaternion.identity, Color.black, parent:pack.transform);
        item?.SetLabel(front);
        return item;
    }

    void AddControllerGuide()
    {
        var panel = new GameObject("Kitchen guide content").transform;
        panel.SetParent(Guide, false);
        panel.localPosition = new Vector3(0, 0, -.59f);
        Vector3 size = Guide.localScale;
        panel.localScale = new Vector3(1f / size.x, 1f / size.y, 1f / size.z);

        Plate(panel,"Guide background",Vector3.zero,new Vector2(size.x,size.y),new Color32(30,30,30,255));

        const float left = -.515f, icon = -.46f, label = -.387f, description = -.155f, sound = .154f;
        void Line(string value, float x, float y, float width, float cap = .021f)
        {
            var line = Text("Guide text",value,new Vector3(x+width*.5f,y,-.003f),
                width,.042f,cap,Quaternion.identity,Color.white,panel);
            line.alignment = TextAlignmentOptions.MidlineLeft;
            float measured = line.GetPreferredValues(value).x;
            if (measured > width) line.fontSize *= width / measured;
        }
        void Rule(float y)
        {
            var rule = Plate(panel,"Divider",new Vector3(0,y,-.001f),new Vector2(1.03f,.002f),
                new Color32(108,108,108,255)).GetComponent<SpriteRenderer>();
            rule.sortingOrder = -1;
        }
        void Row(string name, string action, float y)
        {
            Line("<b>"+name+"</b>",label,y,.213f,.022f);
            Line(action,description,y,.67f);
        }
        void Icon(GuideSymbol symbol,float x,float y,float width = .05f)
        {
            var r = new GameObject(symbol.ToString()).AddComponent<SpriteRenderer>();
            r.transform.SetParent(panel,false);
            r.transform.localPosition = new Vector3(x,y,-.004f);
            r.transform.localScale = Vector3.one*width;
            r.sprite = GuideSprite(symbol);
            r.sortingOrder = -1;
        }

        Line("<b>Kitchen guide</b>",left,.405f,1.03f,.036f);
        Rule(.368f);
        Line("<b>Tasks</b>",left,.334f,1.03f,.026f);
        Icon(GuideSymbol.Package,icon,.281f);
        Line("<b>Find</b>",label,.281f,.213f,.022f);
        Line("Pick up the named package.",description,.297f,.67f);
        Line("Release it over the tray.",description,.264f,.67f);
        Icon(GuideSymbol.Bottle,icon,.209f);
        Line("<b>Read</b>",label,.209f,.213f,.022f);
        Line("Pick up the bottle and read the dose.",description,.225f,.67f);
        Line("Press the matching number.",description,.192f,.67f);

        Rule(.16f);
        Line("<b>Controls</b>",left,.127f,1.03f,.026f);
        Icon(GuideSymbol.Grip,icon,.075f,.058f);
        Row("Grip","Hold to pick up. Release to put down.",.075f);
        Icon(GuideSymbol.Trigger,icon,.014f,.058f);
        Row("Trigger","Press a number button.",.014f);
        ButtonGlyph(panel,"X",new Vector3(icon-.026f,-.047f,-.005f),.046f);
        ButtonGlyph(panel,"A",new Vector3(icon+.026f,-.047f,-.005f),.046f);
        Row("Help","Use the help named under your task.",-.047f);
        Icon(GuideSymbol.Stick,icon,-.108f);
        Row("Right stick","Left/right to turn. Up/down to zoom.",-.108f);

        Rule(-.146f);
        Line("<b>Help</b>",left,-.18f,.2f,.026f);
        Line("<b>Visual</b>",description,-.18f,.26f,.024f);
        Icon(GuideSymbol.Speaker,sound-.038f,-.18f,.044f);
        Line("<b>Speech aid</b>",sound,-.18f,.36f,.024f);
        Line("<b>Find</b>",label,-.241f,.15f,.022f);
        Icon(GuideSymbol.Corners,description-.04f,-.241f);
        Line("Corner markers",description,-.241f,.275f);
        Line("Look at a package.",sound,-.224f,.361f);
        Line("X/A reads its name.",sound,-.257f,.361f);
        Line("<b>Read</b>",label,-.309f,.15f,.022f);
        Icon(GuideSymbol.Lens,description-.04f,-.309f);
        Line("Magnifier",description,-.309f,.275f);
        Line("Look at bottle + X/A.",sound,-.309f,.361f);

        Rule(-.347f);
        Line("Each round has a visual aid, a speech aid or no help.",left,-.381f,1.03f,.02f);
        Line("Visual help stays put, moves aside, or follows your gaze.",left,-.416f,1.03f,.02f);
    }

    internal void SetTrayReady(bool ready)
    {
        if (ready && litRim == null)
        {
            litRim = new Material(paper) { color = Color.white };
            litRim.EnableKeyword("_EMISSION");
            litRim.SetColor("_EmissionColor",Color.white * 1.4f);
        }
        foreach (Renderer rim in trayRim)
            rim.sharedMaterial = ready ? litRim : dark;
        traySign.sharedMaterial = ready ? litRim : dark;
        trayLabel.color = ready ? Color.black : Color.white;
    }

    internal void ReleaseTrayMaterial()
    {
        if (litRim != null) Object.Destroy(litRim);
    }

    enum GuideSymbol { Package, Bottle, Grip, Trigger, Stick, Corners, Lens, Speaker }
    static readonly Sprite[] guideSprites = new Sprite[8];

    // Draw each symbol once in a 32-unit square. Mipmaps keep fine strokes stable in VR.
    static Sprite GuideSprite(GuideSymbol symbol)
    {
        if (guideSprites[(int)symbol]) return guideSprites[(int)symbol];
        const int side = 96;
        var pixels = new Color32[side*side];
        Color ink = Color.white;
        void Stroke(float x,float y,float u,float v,float thickness=3)
        {
            var a = new Vector2(x,y);
            var delta = new Vector2(u,v)-a;
            float length2 = Mathf.Max(.001f,delta.sqrMagnitude);
            for (int j=0;j<side;j++)
            for (int i=0;i<side;i++)
            {
                var p = new Vector2((i+.5f)/3,(j+.5f)/3)-a;
                p -= delta*Mathf.Clamp01(Vector2.Dot(p,delta)/length2);
                if (p.sqrMagnitude <= thickness*thickness*.25f) pixels[j*side+i] = ink;
            }
        }
        void Arc(float x,float y,float radius,float angle)
        {
            Vector2 Point(float t) => new(x+radius*Mathf.Cos(t),y+radius*Mathf.Sin(t));
            var a = Point(-angle);
            for (int i=1;i<=24;i++)
            {
                var b = Point(angle*(i/12f-1));
                Stroke(a.x,a.y,b.x,b.y);
                a=b;
            }
        }
        switch (symbol)
        {
            case GuideSymbol.Package:
                Stroke(4,22,16,28); Stroke(16,28,28,22);
                Stroke(4,22,16,16); Stroke(16,16,28,22);
                Stroke(4,22,4,10); Stroke(28,22,28,10);
                Stroke(4,10,16,4); Stroke(16,4,28,10); Stroke(16,16,16,4);
                break;
            case GuideSymbol.Bottle:
                Stroke(10,28,22,28,4); Stroke(11,24,7,20); Stroke(21,24,25,20);
                Stroke(7,20,7,4); Stroke(25,20,25,4); Stroke(7,4,25,4);
                Stroke(12,13,20,13); Stroke(16,9,16,17);
                break;
            case GuideSymbol.Grip:
            case GuideSymbol.Trigger:
                Stroke(5,24,12,28); Stroke(12,28,23,26); Stroke(23,26,26,22);
                Stroke(26,22,17,19); Stroke(17,19,12,4);
                Stroke(12,4,5,6); Stroke(5,6,9,19); Stroke(9,19,5,24);
                if (symbol == GuideSymbol.Grip)
                {
                    ink=Yellow;
                    Stroke(18,14,15,6,5);
                }
                else
                {
                    ink=Yellow;
                    Stroke(24,18,22,13,5);
                }
                break;
            case GuideSymbol.Stick:
                Stroke(5,5,27,5,4); Stroke(16,6,16,20,5);
                ink=Yellow;
                Stroke(8,23,24,23,8);
                break;
            case GuideSymbol.Corners:
                ink=Yellow;
                for(int x=4;x<=28;x+=24)
                for(int y=4;y<=28;y+=24)
                {
                    Stroke(x,y,x<16?12:20,y,4);
                    Stroke(x,y,x,y<16?12:20,4);
                }
                break;
            case GuideSymbol.Lens:
                Arc(13,19,9,Mathf.PI);
                Stroke(20,12,28,4,4);
                break;
            case GuideSymbol.Speaker:
                Stroke(3,12,3,20); Stroke(3,20,8,20); Stroke(3,12,8,12);
                Stroke(8,20,15,26); Stroke(8,12,15,6); Stroke(15,6,15,26);
                Arc(14,16,8,.67f); Arc(14,16,15,.7f);
                break;
        }
        var texture = new Texture2D(side,side,TextureFormat.RGBA32,true)
        {
            hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp
        };
        texture.SetPixels32(pixels);
        texture.Apply(true,true);
        var sprite = Sprite.Create(texture,new Rect(0,0,side,side),Vector2.one*.5f,side,0,SpriteMeshType.FullRect);
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return guideSprites[(int)symbol] = sprite;
    }

    static Sprite roundedSprite;
    internal static readonly Color Yellow = new Color32(255,212,0,255);

    // With 800 pixels per metre the 16-pixel sliced border has a 2 cm radius.
    internal static Transform Plate(Transform parent,string name,Vector3 position,Vector2 size,Color? tint = null)
    {
        if (!roundedSprite)
        {
            const int side = 40, radius = 16;
            var texture = new Texture2D(side,side,TextureFormat.RGBA32,false);
            texture.hideFlags = HideFlags.HideAndDontSave;
            texture.wrapMode = TextureWrapMode.Clamp;
            for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                var d = new Vector2(Mathf.Max(Mathf.Abs(x+.5f-side/2f)-4,0),Mathf.Max(Mathf.Abs(y+.5f-side/2f)-4,0));
                texture.SetPixel(x,y,new Color(1,1,1,Mathf.Clamp01(radius+.5f-d.magnitude)));
            }
            texture.Apply(false,true);
            roundedSprite = Sprite.Create(texture,new Rect(0,0,side,side),Vector2.one*.5f,800,0,
                SpriteMeshType.FullRect,new Vector4(radius,radius,radius,radius));
            roundedSprite.hideFlags = HideFlags.HideAndDontSave;
        }
        var r = new GameObject(name).AddComponent<SpriteRenderer>();
        r.transform.SetParent(parent,false);
        r.transform.localPosition = position;
        r.sprite = roundedSprite;
        r.drawMode = SpriteDrawMode.Sliced;
        r.size = size;
        r.color = tint ?? new Color32(30,30,30,217);
        r.sortingOrder = -2;
        return r.transform;
    }

    internal Transform ButtonGlyph(Transform parent,string letter,Vector3 position,float diameter)
    {
        var badge = Plate(parent,"Button " + letter,position,Vector2.one*diameter,Yellow);
        badge.GetComponent<SpriteRenderer>().sortingOrder = -1;
        Text("Button letter","<b>"+letter+"</b>",new Vector3(0,0,-.002f),diameter,diameter,diameter*.52f,
            Quaternion.identity,Color.black,badge);
        return badge;
    }

    internal TMP_Text Text(string name, string value, Vector3 position, float width, float height, float capHeight,
        Quaternion rotation, Color? color = null, Transform parent = null)
    {
        var text = new GameObject(name).AddComponent<TextMeshPro>();
        text.transform.SetParent(parent != null ? parent : root, false);
        text.transform.SetLocalPositionAndRotation(position, rotation);
        text.font = font;
        text.alignment = TextAlignmentOptions.Center;
        text.color = color ?? Ink;
        text.rectTransform.sizeDelta = new Vector2(width,height);
        text.textWrappingMode = TextWrappingModes.NoWrap;
        // World-space TMP uses 0.1 Unity units per point. Font metrics also
        // work before an inactive menu has generated its first text mesh.
        text.isOrthographic = false;
        var face = text.font.faceInfo;
        float capRatio = face.capLine > 0 && face.pointSize > 0
            ? face.capLine * face.scale / face.pointSize : .7f;
        text.fontSize = capHeight / (.1f * Mathf.Max(.1f,capRatio));
        text.text = value;
        return text;
    }

    Transform Cube(string name, Vector3 position, Vector3 size, Material material,
        Transform parent = null, bool solid = false, Quaternion? rotation = null)
        => Piece(PrimitiveType.Cube, name, position, size, material, parent, solid, rotation);

    Transform Piece(PrimitiveType primitive, string name, Vector3 position, Vector3 size, Material material,
        Transform parent = null, bool solid = false, Quaternion? rotation = null)
    {
        var go = GameObject.CreatePrimitive(primitive);
        go.name = name;
        go.transform.SetParent(parent != null ? parent : root, false);
        go.transform.SetLocalPositionAndRotation(position, rotation ?? Quaternion.identity);
        go.transform.localScale = size;
        var renderer = go.GetComponent<Renderer>();
        renderer.sharedMaterial = material;
        if (name is "Ceiling" or "Window wall" or "Guide wall" or "Reading wall" or "Rear wall"
            or "Package" or "Cap" or "Paper label")
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        if (!solid || editorPreview)
        {
            var collider = go.GetComponent<Collider>();
            collider.enabled = false;
            if (editorPreview)
                Object.DestroyImmediate(collider);
            else
                Object.Destroy(collider);
        }
        return go.transform;
    }
}
