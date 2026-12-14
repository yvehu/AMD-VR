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
    internal static readonly int[] DoseCounts = { 2, 1, 3 };

    internal static string DoseText(int form)
        => $"Take {DoseCounts[form]} {(DoseCounts[form] == 1 ? "tablet" : "tablets")} daily\nwith food.";
    internal readonly AMDKitchenItem[] Pantry = new AMDKitchenItem[12];
    internal readonly AMDKitchenItem Dose;
    internal readonly Transform Guide, Tray, Card;
    internal readonly BoxCollider CardTarget;
    internal readonly TMP_Text Prompt, Status, Magnified, ZoomBadge;
    readonly TMP_Text readPrompt;
    internal readonly Transform Magnifier, ReadingOffer;
    internal static readonly Vector2 MagnifierSize = new(.78f,.33f);
    internal static readonly Vector2 OfferSize = new(.53f,.105f);
    internal readonly TMP_Text[] CardRows = new TMP_Text[6];

    readonly Material plaster, oak, sage, paper, glass, dark, accent;
    readonly TMP_FontAsset font;
    readonly Transform root;
    readonly bool editorPreview;
    readonly Quaternion facesRight = Quaternion.Euler(0, -90, 0);
    readonly Quaternion facesLeft = Quaternion.Euler(0, 90, 0);

    internal AMDKitchenLayout(Transform root, TMP_FontAsset font, Material plaster, Material oak, Material sage,
        Material paper, Material glass, Material dark, Material accent, Material guideArtwork, bool editorPreview = false)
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
        Piece(PrimitiveType.Cylinder, "Standing mat", new Vector3(0,.005f,0), new Vector3(.8f,.005f,.8f), dark);
        Piece(PrimitiveType.Cylinder, "Ceiling diffuser", new Vector3(0,2.65f,.3f), new Vector3(.41f,.025f,.41f), paper);
        Light lamp = new GameObject("Warm ceiling lamp").AddComponent<Light>();
        lamp.transform.SetParent(root, false);
        lamp.transform.position = new Vector3(0,2.58f,.3f);
        lamp.type = LightType.Point;
        lamp.color = new Color(1,.84f,.66f);
        lamp.intensity = 1.3f;
        lamp.range = 5f;

        Guide = Cube("Controller guide", new Vector3(-1.92f,1.47f,.58f), new Vector3(1.12f,.80f,.055f), paper, rotation: facesRight);
        Piece(PrimitiveType.Quad, "English controller guide", new Vector3(0,0,-.505f), Vector3.one,
            guideArtwork, Guide);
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
        foreach (float side in new[] { -1f, 1f })
        {
            Cube("Tray long rim", new Vector3(0,.970f,1.40f + side*.14f), new Vector3(.46f,.026f,.018f), dark);
            Cube("Tray short rim", new Vector3(side*.22f,.970f,1.40f), new Vector3(.018f,.026f,.27f), dark);
        }
        AddCounterDetails();
        Text("Find station title", "FIND IT", new Vector3(0,1.90f,1.61f), 1.4f,.11f,.052f, Quaternion.identity);
        Prompt = Text("Current task", "", new Vector3(0,2.52f,1.89f),
            3.1f,.20f,.043f, Quaternion.identity);
        Status = Text("Task status", "Aim at the tray. Release the grip.", new Vector3(0,.76f,1.471f),
            2.27f,.15f,.025f, Quaternion.identity, Color.white);

        Cube("Reading cabinet", new Vector3(1.73f,.44f,0), new Vector3(.49f,.88f,1.85f), sage, solid:true);
        Cube("Reading worktop", new Vector3(1.66f,.90f,0), new Vector3(.58f,.04f,1.85f), oak, solid:true);
        Text("Read station title", "READ IT", new Vector3(1.935f,1.95f,0), 1.35f,.14f,.060f, facesLeft);
        Text("Read station entry", "Read the bottle label or the reading card", new Vector3(1.935f,1.79f,0), 1.38f,.16f,.026f, facesLeft);
        readPrompt = Text("Reading task prompt", "", new Vector3(1.927f,2.31f,0), 1.78f,.30f,.034f, facesLeft);
        readPrompt.textWrappingMode = TextWrappingModes.Normal;
        Dose = CreatePack("Vitamin D3", new Vector3(1.52f,.92f,-.40f), facesLeft, true, paper, true);
        var cardRotation = facesLeft * Quaternion.Euler(16f,0,0);
        Card = Cube("Graded reading card", new Vector3(1.55f,1.15f,.39f), new Vector3(.54f,.40f,.023f), paper, solid:true, rotation: cardRotation);
        CardTarget = Card.GetComponent<BoxCollider>();
        for (int row = 0; row < CardRows.Length; row++)
        {
            var local = new Vector3(0,.132f-row*.052f,-.014f);
            CardRows[row] = Text("Reading row " + (row+1), CardForms[0][row], Card.position+cardRotation*local,
                .51f,.047f, CapHeights[row], cardRotation, Color.black);
        }

        Magnifier = new GameObject("World-fixed reading window").transform;
        Magnifier.SetParent(root, false);
        Cube("Magnifier card", Vector3.zero, new Vector3(MagnifierSize.x,MagnifierSize.y,.024f), paper, Magnifier);
        ZoomBadge = Text("Magnification", "2× magnifier", new Vector3(0,.109f,-.015f), .73f,.08f,.028f, Quaternion.identity, parent:Magnifier);
        Magnified = Text("Magnified content", "", new Vector3(0,-.034f,-.015f), .73f,.21f,.034f, Quaternion.identity, Color.black, parent:Magnifier);
        Magnified.textWrappingMode = TextWrappingModes.Normal;
        Magnified.overflowMode = TextOverflowModes.Truncate;
        Magnifier.gameObject.SetActive(false);

        ReadingOffer = new GameObject("Reading help offer").transform;
        ReadingOffer.SetParent(root, false);
        Cube("Reading help card", Vector3.zero, new Vector3(OfferSize.x,OfferSize.y,.020f), paper, ReadingOffer);
        Text("Reading help prompt", "Press X or A to magnify", new Vector3(0,0,-.012f),
            .50f,.08f,.023f, Quaternion.identity, parent:ReadingOffer);
        ReadingOffer.gameObject.SetActive(false);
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

    AMDKitchenItem CreatePack(string title, Vector3 basePosition, Quaternion rotation, bool round, Material package, bool dose = false)
    {
        Vector3 size = dose ? new Vector3(.10f,.15f,.10f) : round ? new Vector3(.12f,.17f,.12f) : new Vector3(.16f,.20f,.10f);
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
                new Vector3(size.x*1.02f,.013f,size.z*1.02f), dose ? dark : sage, pack.transform);
        Cube("Paper label", new Vector3(0,0,-size.z*.5f-.001f), new Vector3(size.x*.97f, size.y*.69f, .003f), paper, pack.transform);
        var front = Text("Front label", title.Replace(" ", "\n"), new Vector3(0,0,-size.z*.5f-.004f),
            size.x*1.025f,size.y*.74f,dose || title is "Multivitamin" or "Calcium" ? .017f : .023f, Quaternion.identity, Color.black, parent:pack.transform);
        item?.SetLabel(front);
        if (dose)
        {
            Cube("Dose label paper", new Vector3(0,0,size.z*.5f+.001f), new Vector3(size.x*.98f,.092f,.003f), paper, pack.transform);
            var back = Text("Dose label", DoseText(0), new Vector3(0,0,size.z*.5f+.004f),
                .107f,.078f,.006f, Quaternion.Euler(0,180,0), Color.black, parent:pack.transform);
            item?.SetLabel(back);
        }
        return item;
    }

    internal Transform CreateDemoMenu(Transform camera, out TMP_Text rows)
    {
        var menu = new GameObject("Kitchen demo menu").transform;
        menu.SetParent(camera, false);
        menu.localPosition = new Vector3(0, 0, 1.15f);
        Cube("Menu background", Vector3.zero, new Vector3(.94f,.81f,.018f), paper, menu);
        Text("Menu title", "Kitchen demo", new Vector3(0,.335f,-.012f), .86f,.075f,.037f,
            Quaternion.identity, parent:menu);
        rows = Text("Menu options", "", new Vector3(0,.004f,-.012f), .84f,.53f,.026f,
            Quaternion.identity, parent:menu);
        rows.alignment = TextAlignmentOptions.TopLeft;
        rows.lineSpacing = 32;
        Text("Menu controls", "Right stick: choose   X / A: confirm   Y / B: close",
            new Vector3(0,-.337f,-.012f), .87f,.064f,.022f, Quaternion.identity, parent:menu);
        menu.gameObject.SetActive(false);
        return menu;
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
        text.fontSize = 1f;
        text.text = "H";
        text.ForceMeshUpdate();
        if (text.textInfo.characterCount != 0)
        {
            var glyph = text.textInfo.characterInfo[0];
            text.fontSize = capHeight / Mathf.Max(.001f, glyph.topLeft.y - glyph.bottomLeft.y);
        }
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
            or "Package" or "Cap" or "Paper label" or "Dose label paper")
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
