using System;
using System.Collections.Generic;
using System.Drawing;

namespace Soft3D
{
    public enum RenderMode { Wireframe, Solid, WireframeAndSolid }

    // =============================================================
    //  RENDERER – softvérový vykresľovací reťazec (pipeline)
    // -------------------------------------------------------------
    //  Postup pre každý vrchol:
    //    lokálne  --World-->  svetové  --View-->  pohľadové
    //    --Projection--> clip  --delenie w--> NDC  --viewport--> obraz
    //
    //  MALIAROV ALGORITMUS:
    //  trojuholníky sa zoradia podľa vzdialenosti od kamery
    //  (priemerná pohľadová hĺbka) a kreslia sa od najvzdialenejších
    //  po najbližšie, takže bližšie prekryjú vzdialenejšie.
    // =============================================================

    public class Renderer
    {
        public Color Background = Color.FromArgb(30, 30, 38);
        public Color WireColor  = Color.Black;
        public Color GridColor  = Color.FromArgb(90, 90, 110);
        public bool ShowGrid = true;
        public bool BackfaceCull = false;
        public RenderMode Mode = RenderMode.WireframeAndSolid;

        // --- textúra ---
        public bool UseTexture = false;     // zobraziť model s textúrou?
        public Texture Texture = null;      // načítaný obrázok (alebo null)

        // =========================================================
        //  OSVETLENIE / MATERIÁL (Phongov model, ploché tieňovanie)
        // ---------------------------------------------------------
        //  Pre každý trojuholník sa z jeho normály (plochy) počíta:
        //    výsledok = ambient + difúz + spekulárny odlesk
        //  Difúzna zložka = vlastná farba plôšky (alebo texel) škálovaná
        //  intenzitou svetla a kosínusom uhla (N·L). Spekulárny odlesk
        //  je Blinn–Phong: (N·H)^lesklosť, vo farbe odlesku.
        //  Ploché (flat) tieňovanie = jedna normála na celý trojuholník
        //  (sedí na maliarov algoritmus, ktorý vypĺňa plôšku 1 farbou).
        // =========================================================
        public bool Lighting = false;          // zapnúť osvetlenie?
        public bool Headlight = true;          // svetlo z pozície kamery (čelovka)
        public Vector3 LightDir = new Vector3(0.4, 0.9, 0.6); // smer k svetlu (ak nie headlight)
        public Color LightColor = Color.White;     // farba svetla
        public Color AmbientColor = Color.White;   // farba okolitého (ambient) svetla
        public Color SpecularColor = Color.White;  // farba zrkadlového odlesku
        public double AmbientStrength = 0.25;   // intenzita ambient (0..2)
        public double DiffuseStrength = 0.90;   // intenzita difúznej zložky
        public double SpecularStrength = 0.60;  // intenzita odlesku
        public double Shininess = 32;           // lesklosť (exponent odlesku)

        // pomocná štruktúra pre zoradenie trojuholníkov
        private struct ProjTri
        {
            public double ax, ay, bx, by, cx, cy; // obrazové súradnice
            public double depth;                   // vzdialenosť od kamery
            public int color;                      // plná (už nasvietená) farba pre netextúrovaný režim
            // textúra: UV rohov + prevrátené w (na perspektívnu korekciu)
            public double uA, vA, uB, vB, uC, vC;
            public double iwA, iwB, iwC;
            // osvetlenie: modulácia základnej farby (m) + pripočítaný odlesk (s), per kanál 0..1
            public double mr, mg, mb, sr, sg, sb;
        }

        private static int Clamp255(double v)
        {
            int i = (int)(v + 0.5);
            return i < 0 ? 0 : (i > 255 ? 255 : i);
        }

        public void Render(FastBitmap fb, Camera cam, List<Model3D> models)
        {
            fb.Clear(Background);

            double aspect = (double)fb.Width / fb.Height;
            Matrix4x4 view = cam.ViewMatrix();
            Matrix4x4 proj = cam.ProjectionMatrix(aspect);
            Matrix4x4 vp = proj * view; // pre projekciu naraz

            // 1) MRIEŽKA (styčná rovina) – kreslí sa ako prvá (podlaha)
            if (ShowGrid)
                DrawGrid(fb, vp);

            // 2) MODELY – zber trojuholníkov pre maliarov algoritmus
            var list = new List<ProjTri>();
            foreach (var model in models)
            {
                Matrix4x4 world = model.WorldMatrix();
                Matrix4x4 mvView = view * world; // do pohľadového priestoru (na hĺbku)

                foreach (var t in model.Triangles)
                {
                    Vector3 va = model.Vertices[t.A];
                    Vector3 vb = model.Vertices[t.B];
                    Vector3 vc = model.Vertices[t.C];

                    // pohľadové súradnice (na hĺbku a orezanie pred kamerou)
                    Vector3 ea = mvView.TransformPoint(va);
                    Vector3 eb = mvView.TransformPoint(vb);
                    Vector3 ec = mvView.TransformPoint(vc);

                    // orezanie blízkej roviny: zahodíme trojuholník, ak je
                    // ktorýkoľvek vrchol pred kamerou (z >= -near). Jednoduché,
                    // ale spoľahlivé (nerobíme plné clipping delenie).
                    double zlim = -cam.Near;
                    if (ea.Z >= zlim || eb.Z >= zlim || ec.Z >= zlim) continue;

                    // voliteľné orezanie zadných stien (v pohľadovom priestore)
                    if (BackfaceCull)
                    {
                        Vector3 n = Vector3.Cross(eb - ea, ec - ea);
                        // kamera je v počiatku, pohľad na trojuholník = ea
                        if (Vector3.Dot(n, ea) >= 0) continue;
                    }

                    // projekcia do obrazu (s w pre perspektívnu korekciu textúry)
                    if (!Project(vp, va, world, fb, out double sax, out double say, out double waw)) continue;
                    if (!Project(vp, vb, world, fb, out double sbx, out double sby, out double wbw)) continue;
                    if (!Project(vp, vc, world, fb, out double scx, out double scy, out double wcw)) continue;

                    double depth = -(ea.Z + eb.Z + ec.Z) / 3.0; // väčšie = ďalej

                    // -------- OSVETLENIE (Phong, ploché tieňovanie) --------
                    // predvolene: žiadne svetlo → modulácia 1, odlesk 0 (farba bez zmeny)
                    double mr = 1, mg = 1, mb = 1, sr = 0, sg = 0, sb = 0;
                    int litColor = t.Color.ToArgb();
                    if (Lighting)
                    {
                        // svetové pozície + normála plôšky
                        Vector3 wa = world.TransformPoint(va);
                        Vector3 wb = world.TransformPoint(vb);
                        Vector3 wc = world.TransformPoint(vc);
                        Vector3 N = Vector3.Cross(wb - wa, wc - wa).Normalized();
                        Vector3 center = (wa + wb + wc) * (1.0 / 3.0);
                        Vector3 Vd = (cam.Position - center).Normalized(); // k pozorovateľovi
                        if (Vector3.Dot(N, Vd) < 0) N = N * -1.0;          // obojstranné svietenie
                        Vector3 Ld = Headlight ? Vd : LightDir.Normalized(); // smer k svetlu

                        double ndl = Vector3.Dot(N, Ld);
                        if (ndl < 0) ndl = 0;
                        double specf = 0;
                        if (ndl > 0)
                        {
                            Vector3 H = (Ld + Vd).Normalized();   // Blinn–Phong polovičný vektor
                            double nh = Vector3.Dot(N, H);
                            if (nh < 0) nh = 0;
                            specf = Math.Pow(nh, Shininess);
                        }

                        double lr = LightColor.R / 255.0, lg = LightColor.G / 255.0, lb = LightColor.B / 255.0;
                        double ar = AmbientColor.R / 255.0, ag = AmbientColor.G / 255.0, ab = AmbientColor.B / 255.0;
                        double pr = SpecularColor.R / 255.0, pg = SpecularColor.G / 255.0, pb = SpecularColor.B / 255.0;

                        // modulácia základnej farby = ambient + difúz (per kanál)
                        mr = ar * AmbientStrength + lr * ndl * DiffuseStrength;
                        mg = ag * AmbientStrength + lg * ndl * DiffuseStrength;
                        mb = ab * AmbientStrength + lb * ndl * DiffuseStrength;
                        // odlesk (pripočíta sa, nemodulovaný farbou povrchu)
                        sr = pr * lr * specf * SpecularStrength;
                        sg = pg * lg * specf * SpecularStrength;
                        sb = pb * lb * specf * SpecularStrength;

                        // nasvietená plná farba pre netextúrovaný režim
                        Color bc = t.Color;
                        int rr = Clamp255((bc.R * mr + sr * 255.0));
                        int gg = Clamp255((bc.G * mg + sg * 255.0));
                        int bb = Clamp255((bc.B * mb + sb * 255.0));
                        litColor = (255 << 24) | (rr << 16) | (gg << 8) | bb;
                    }

                    list.Add(new ProjTri
                    {
                        ax = sax, ay = say, bx = sbx, by = sby, cx = scx, cy = scy,
                        depth = depth, color = litColor,
                        uA = t.UvA.X, vA = t.UvA.Y,
                        uB = t.UvB.X, vB = t.UvB.Y,
                        uC = t.UvC.X, vC = t.UvC.Y,
                        iwA = 1.0 / waw, iwB = 1.0 / wbw, iwC = 1.0 / wcw,
                        mr = mr, mg = mg, mb = mb, sr = sr, sg = sg, sb = sb
                    });
                }
            }

            // maliarov algoritmus: zoradiť od najvzdialenejších
            list.Sort((p, q) => q.depth.CompareTo(p.depth));

            int wireArgb = WireColor.ToArgb();
            bool textured = UseTexture && Texture != null;
            foreach (var p in list)
            {
                if (Mode == RenderMode.Solid || Mode == RenderMode.WireframeAndSolid)
                {
                    if (textured)
                        fb.FillTriangleTextured(p.ax, p.ay, p.bx, p.by, p.cx, p.cy,
                            p.uA, p.vA, p.uB, p.vB, p.uC, p.vC,
                            p.iwA, p.iwB, p.iwC,
                            p.mr, p.mg, p.mb, p.sr, p.sg, p.sb, Texture);
                    else
                        fb.FillTriangle(p.ax, p.ay, p.bx, p.by, p.cx, p.cy, p.color);
                }

                if (Mode == RenderMode.Wireframe || Mode == RenderMode.WireframeAndSolid)
                {
                    int wc = (Mode == RenderMode.Wireframe) ? p.color : wireArgb;
                    fb.DrawLine((int)p.ax, (int)p.ay, (int)p.bx, (int)p.by, wc);
                    fb.DrawLine((int)p.bx, (int)p.by, (int)p.cx, (int)p.cy, wc);
                    fb.DrawLine((int)p.cx, (int)p.cy, (int)p.ax, (int)p.ay, wc);
                }
            }
        }

        // Projekcia jedného bodu: lokál -> svet -> ... -> obraz.
        // World už máme zvlášť, lebo na hĺbku počítame view-priestor.
        // Vracia aj w (clip-space) pre perspektívnu korekciu textúry.
        private bool Project(Matrix4x4 vp, Vector3 local, Matrix4x4 world,
                             FastBitmap fb, out double sx, out double sy, out double w)
        {
            Vector3 wpt = world.TransformPoint(local);
            vp.Transform(wpt, out double x, out double y, out double z, out double ww);
            sx = sy = 0; w = ww;
            if (ww <= 1e-6) return false; // za kamerou
            double ndcx = x / ww;
            double ndcy = y / ww;
            sx = (ndcx * 0.5 + 0.5) * fb.Width;
            sy = (1.0 - (ndcy * 0.5 + 0.5)) * fb.Height;
            return true;
        }

        // 3D mriežka v rovine y=0
        private void DrawGrid(FastBitmap fb, Matrix4x4 vp)
        {
            int half = 10;       // počet čiar na každú stranu
            double step = 1.0;
            int gc = GridColor.ToArgb();
            int axisX = Color.FromArgb(200, 80, 80).ToArgb();  // os X červená
            int axisZ = Color.FromArgb(80, 120, 220).ToArgb(); // os Z modrá

            for (int i = -half; i <= half; i++)
            {
                double p = i * step;
                int col1 = (i == 0) ? axisZ : gc;
                int col2 = (i == 0) ? axisX : gc;
                // čiary rovnobežné s osou X
                DrawWorldLine(fb, vp, new Vector3(-half, 0, p), new Vector3(half, 0, p), col2);
                // čiary rovnobežné s osou Z
                DrawWorldLine(fb, vp, new Vector3(p, 0, -half), new Vector3(p, 0, half), col1);
            }
        }

        // Čiara medzi dvoma svetovými bodmi s jednoduchým orezaním pri kamere
        private void DrawWorldLine(FastBitmap fb, Matrix4x4 vp, Vector3 a, Vector3 b, int argb)
        {
            vp.Transform(a, out double ax, out double ay, out double az, out double aw);
            vp.Transform(b, out double bx, out double by, out double bz, out double bw);
            if (aw <= 1e-6 || bw <= 1e-6) return; // aspoň jeden za kamerou -> preskoč
            int x0 = (int)((ax / aw * 0.5 + 0.5) * fb.Width);
            int y0 = (int)((1 - (ay / aw * 0.5 + 0.5)) * fb.Height);
            int x1 = (int)((bx / bw * 0.5 + 0.5) * fb.Width);
            int y1 = (int)((1 - (by / bw * 0.5 + 0.5)) * fb.Height);
            fb.DrawLine(x0, y0, x1, y1, argb);
        }
    }
}
