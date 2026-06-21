using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Soft3D
{
    // =============================================================
    //  HLAVNÝ FORMULÁR – celé UI je postavené v kóde (bez designera),
    //  aby sa projekt dal jednoducho skopírovať a spustiť.
    // =============================================================
    public class MainForm : Form
    {
        private PictureBox _canvas;
        private FastBitmap _fb;
        private readonly Camera _cam = new Camera();
        private readonly Renderer _renderer = new Renderer();
        private readonly List<Model3D> _models = new List<Model3D>();

        private Color _modelColor = Color.FromArgb(210, 170, 90);

        // ovládacie prvky
        private NumericUpDown nPosX, nPosY, nPosZ, nYaw, nPitch, nRoll, nFov, nNear, nFar;
        private NumericUpDown nMx, nMy, nMz, nMrx, nMry, nMrz, nMsx, nMsy, nMsz;
        private NumericUpDown nMoveStep, nAngleStep;
        private ComboBox cbModel, cbMode;
        private CheckBox chkGrid, chkCull, chkAuto, chkTexture;
        private Label lblTexInfo;
        private bool _suppress = false;

        // --- osvetlenie / materiál ---
        private CheckBox chkLight, chkHeadlight;
        private NumericUpDown nLx, nLy, nLz, nAmb, nDif, nSpec, nShin;

        // Pevné rozmery plátna (žiadne dokovanie, žiadne prepočty veľkosti)
        private const int CanvasW = 850;
        private const int CanvasH = 760;

        public MainForm()
        {
            Text = "Soft3D – softvérový 3D renderer (stredové premietanie)";
            ClientSize = new Size(1200, 760);            // pevná vnútorná plocha
            FormBorderStyle = FormBorderStyle.FixedSingle; // okno sa nedá ťahať za rohy
            MaximizeBox = false;                          // bez maximalizácie
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;            // aby formulár chytal šípky
            DoubleBuffered = true;

            BuildUi();
            BuildScene();
            HookKeys();
            SyncControlsFromState();
        }

        // -------------------- UI --------------------
        private void BuildUi()
        {
            // ŽIADNY Dock – všetko v absolútnych pozíciách.
            // Plátno vľavo: (0,0), rozmer 850 x 760.
            _canvas = new PictureBox
            {
                Location = new Point(0, 0),
                Size = new Size(CanvasW, CanvasH),
                BackColor = Color.Black,
                SizeMode = PictureBoxSizeMode.Normal
            };

            // Ovládací panel vpravo: (850,0), šírka 350, výška 760.
            var side = new FlowLayoutPanel
            {
                Location = new Point(CanvasW, 0),
                Size = new Size(350, CanvasH),
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = SystemColors.Control,
                Padding = new Padding(8)
            };

            // --- výber modelu ---
            side.Controls.Add(Header("Model"));
            cbModel = new ComboBox { Width = 300, DropDownStyle = ComboBoxStyle.DropDownList };
            cbModel.Items.AddRange(ModelFactory.Names);
            cbModel.SelectedIndex = 0;
            cbModel.SelectedIndexChanged += (s, e) => { BuildScene(); Recalc(); };
            side.Controls.Add(cbModel);

            // --- režim zobrazenia ---
            side.Controls.Add(Header("Režim zobrazenia"));
            cbMode = new ComboBox { Width = 300, DropDownStyle = ComboBoxStyle.DropDownList };
            cbMode.Items.AddRange(new object[] { "Wireframe", "Solid mesh", "Wireframe + Solid" });
            cbMode.SelectedIndex = 2;
            cbMode.SelectedIndexChanged += (s, e) =>
            {
                _renderer.Mode = (RenderMode)cbMode.SelectedIndex;
                Recalc();
            };
            side.Controls.Add(cbMode);

            // --- kamera: pozícia ---
            side.Controls.Add(Header("Kamera – pozícia (X, Y, Z)"));
            side.Controls.Add(Row(out nPosX, "X", -999, 999, 0.1, OnCamChanged,
                                  out nPosY, "Y", -999, 999, 0.1, OnCamChanged,
                                  out nPosZ, "Z", -999, 999, 0.1, OnCamChanged));

            // --- kamera: rotácia ---
            side.Controls.Add(Header("Kamera – rotácia (Yaw, Pitch, Roll °)"));
            side.Controls.Add(Row(out nYaw, "Y", -360, 360, 1, OnCamChanged,
                                  out nPitch, "P", -360, 360, 1, OnCamChanged,
                                  out nRoll, "R", -360, 360, 1, OnCamChanged));

            // --- kamera: optika ---
            side.Controls.Add(Header("Kamera – optika"));
            side.Controls.Add(Row(out nFov, "FOV", 5, 175, 1, OnCamChanged,
                                  out nNear, "Near", 0.01, 10, 0.01, OnCamChanged,
                                  out nFar, "Far", 10, 5000, 10, OnCamChanged));

            // --- pohyb / krok ---
            side.Controls.Add(Header("Krok pohybu / rotácie"));
            side.Controls.Add(Row2(out nMoveStep, "posun", 0.05, 50, 0.05, 0.5,
                                   out nAngleStep, "uhol °", 1, 90, 1, 5));

            // --- tlačidlá panning ---
            side.Controls.Add(Header("Panning (relatívne ku kamere)"));
            side.Controls.Add(ButtonGrid(new[]
            {
                Btn("◀ vľavo",  () => { _cam.MoveRight(-Step()); AfterCam(); }),
                Btn("vpravo ▶", () => { _cam.MoveRight(Step());  AfterCam(); }),
                Btn("▲ vpred",  () => { _cam.MoveForward(Step()); AfterCam(); }),
                Btn("▼ vzad",   () => { _cam.MoveForward(-Step());AfterCam(); }),
                Btn("hore +",   () => { _cam.MoveUp(Step());  AfterCam(); }),
                Btn("dole −",   () => { _cam.MoveUp(-Step()); AfterCam(); }),
            }));

            // --- tlačidlá rotácia ---
            side.Controls.Add(Header("Rotácia kamery podľa osí"));
            side.Controls.Add(ButtonGrid(new[]
            {
                Btn("Yaw +",   () => { _cam.Yaw   += Ang(); AfterCam(); }),
                Btn("Yaw −",   () => { _cam.Yaw   -= Ang(); AfterCam(); }),
                Btn("Pitch +", () => { _cam.Pitch += Ang(); AfterCam(); }),
                Btn("Pitch −", () => { _cam.Pitch -= Ang(); AfterCam(); }),
                Btn("Roll +",  () => { _cam.Roll  += Ang(); AfterCam(); }),
                Btn("Roll −",  () => { _cam.Roll  -= Ang(); AfterCam(); }),
            }));

            side.Controls.Add(Btn("Reset kamery", () =>
            {
                _cam.Position = new Vector3(0, 2, 8);
                _cam.Yaw = _cam.Pitch = _cam.Roll = 0;
                _cam.FovYdeg = 60; _cam.Near = 0.1; _cam.Far = 500;
                SyncControlsFromState(); Recalc();
            }, 300));

            // --- transformácia modelu ---
            side.Controls.Add(Header("Model – pozícia"));
            side.Controls.Add(Row(out nMx, "X", -99, 99, 0.1, OnModelChanged,
                                  out nMy, "Y", -99, 99, 0.1, OnModelChanged,
                                  out nMz, "Z", -99, 99, 0.1, OnModelChanged));
            side.Controls.Add(Header("Model – rotácia (°)"));
            side.Controls.Add(Row(out nMrx, "X", -360, 360, 1, OnModelChanged,
                                  out nMry, "Y", -360, 360, 1, OnModelChanged,
                                  out nMrz, "Z", -360, 360, 1, OnModelChanged));
            side.Controls.Add(Header("Model – mierka"));
            side.Controls.Add(Row(out nMsx, "X", 0.1, 20, 0.1, OnModelChanged,
                                  out nMsy, "Y", 0.1, 20, 0.1, OnModelChanged,
                                  out nMsz, "Z", 0.1, 20, 0.1, OnModelChanged));

            // --- farby ---
            side.Controls.Add(Header("Farby"));
            side.Controls.Add(Btn("Farba modelu", () => PickColor(c => { _modelColor = c; _models[0].SetAllColors(c); Recalc(); }), 300));
            side.Controls.Add(Btn("Farba pozadia", () => PickColor(c => { _renderer.Background = c; Recalc(); }), 300));
            side.Controls.Add(Btn("Farba wireframe", () => PickColor(c => { _renderer.WireColor = c; Recalc(); }), 300));
            side.Controls.Add(Btn("Farba mriežky", () => PickColor(c => { _renderer.GridColor = c; Recalc(); }), 300));

            // --- textúra ---
            side.Controls.Add(Header("Textúra"));
            side.Controls.Add(Btn("Načítať obrázok textúry…", () => LoadTexture(), 300));
            chkTexture = new CheckBox { Text = "Zobraziť s textúrou", Checked = false, Width = 300, Enabled = false };
            chkTexture.CheckedChanged += (s, e) => { _renderer.UseTexture = chkTexture.Checked; Recalc(); };
            side.Controls.Add(chkTexture);
            lblTexInfo = new Label { Text = "(žiadna textúra načítaná)", AutoSize = false, Width = 300, Height = 18, ForeColor = Color.Gray };
            side.Controls.Add(lblTexInfo);

            // --- osvetlenie / materiál ---
            side.Controls.Add(Header("Osvetlenie / materiál"));
            chkLight = new CheckBox { Text = "Zapnúť osvetlenie (Phong)", Checked = false, Width = 300 };
            chkLight.CheckedChanged += (s, e) => { _renderer.Lighting = chkLight.Checked; Recalc(); };
            side.Controls.Add(chkLight);

            chkHeadlight = new CheckBox { Text = "Svetlo z kamery (headlight)", Checked = true, Width = 300 };
            chkHeadlight.CheckedChanged += (s, e) => { _renderer.Headlight = chkHeadlight.Checked; Recalc(); };
            side.Controls.Add(chkHeadlight);

            side.Controls.Add(new Label { Text = "Smer svetla (X, Y, Z) – ak nie je headlight:", Width = 320, Height = 16 });
            side.Controls.Add(Row(out nLx, "X", -10, 10, 0.1, OnLightChanged,
                                  out nLy, "Y", -10, 10, 0.1, OnLightChanged,
                                  out nLz, "Z", -10, 10, 0.1, OnLightChanged));

            side.Controls.Add(new Label { Text = "Intenzita: Ambient · Difúz · Spekulár:", Width = 320, Height = 16 });
            side.Controls.Add(Row(out nAmb, "A", 0, 3, 0.05, OnLightChanged,
                                  out nDif, "D", 0, 3, 0.05, OnLightChanged,
                                  out nSpec, "S", 0, 3, 0.05, OnLightChanged));

            // lesklosť (1 číselník vo vlastnom riadku)
            nShin = MakeNum(1, 256, 1, OnLightChanged);
            var shinRow = new FlowLayoutPanel { Width = 320, AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
            shinRow.Controls.Add(new Label { Text = "Lesklosť", Width = 70, TextAlign = ContentAlignment.MiddleRight });
            shinRow.Controls.Add(nShin);
            side.Controls.Add(shinRow);

            // predvolené hodnoty (bez vyvolania prepočtu)
            _suppress = true;
            nLx.Value = 0; nLy.Value = 1; nLz.Value = 0;
            nAmb.Value = (decimal)0.25; nDif.Value = (decimal)0.90; nSpec.Value = (decimal)0.60;
            nShin.Value = 32;
            _suppress = false;

            side.Controls.Add(Btn("Farba svetla", () => PickColor(c => { _renderer.LightColor = c; Recalc(); }), 300));
            side.Controls.Add(Btn("Farba ambient", () => PickColor(c => { _renderer.AmbientColor = c; Recalc(); }), 300));
            side.Controls.Add(Btn("Farba odlesku (specular)", () => PickColor(c => { _renderer.SpecularColor = c; Recalc(); }), 300));

            // --- prepínače ---
            side.Controls.Add(Header("Scéna"));
            chkGrid = new CheckBox { Text = "Zobraziť 3D mriežku", Checked = true, Width = 300 };
            chkGrid.CheckedChanged += (s, e) => { _renderer.ShowGrid = chkGrid.Checked; Recalc(); };
            side.Controls.Add(chkGrid);

            chkCull = new CheckBox { Text = "Orezať zadné steny (backface)", Checked = false, Width = 300 };
            chkCull.CheckedChanged += (s, e) => { _renderer.BackfaceCull = chkCull.Checked; Recalc(); };
            side.Controls.Add(chkCull);

            chkAuto = new CheckBox { Text = "Automaticky prepočítať", Checked = true, Width = 300 };
            side.Controls.Add(chkAuto);

            side.Controls.Add(Btn("PREPOČÍTAŤ", () => Render(), 300, true));

            // priame pridanie – bez dokovania, bez kontajnerov
            Controls.Add(_canvas);
            Controls.Add(side);
        }

        // -------------------- pomocníci UI --------------------
        private Label Header(string t) => new Label
        {
            Text = t,
            AutoSize = false,
            Width = 320,
            Height = 22,
            Font = new Font(Font, FontStyle.Bold),
            Margin = new Padding(0, 10, 0, 2)
        };

        private Button Btn(string text, Action onClick, int width = 96, bool accent = false)
        {
            var b = new Button { Text = text, Width = width, Height = 30, Margin = new Padding(2) };
            if (accent) { b.BackColor = Color.FromArgb(70, 130, 200); b.ForeColor = Color.White; }
            b.Click += (s, e) => onClick();
            return b;
        }

        private FlowLayoutPanel ButtonGrid(Button[] buttons)
        {
            var p = new FlowLayoutPanel { Width = 320, AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = true };
            foreach (var b in buttons) p.Controls.Add(b);
            return p;
        }

        private NumericUpDown MakeNum(decimal min, decimal max, double inc, EventHandler onChange)
        {
            var n = new NumericUpDown
            {
                Minimum = min,
                Maximum = max,
                DecimalPlaces = 2,
                Increment = (decimal)inc,
                Width = 86,
                Margin = new Padding(2)
            };
            n.ValueChanged += onChange;
            return n;
        }

        // riadok s 3 číselníkmi + popismi
        private FlowLayoutPanel Row(out NumericUpDown a, string la, double amin, double amax, double ainc, EventHandler ah,
                                    out NumericUpDown b, string lb, double bmin, double bmax, double binc, EventHandler bh,
                                    out NumericUpDown c, string lc, double cmin, double cmax, double cinc, EventHandler ch)
        {
            var p = new FlowLayoutPanel { Width = 320, AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
            a = MakeNum((decimal)amin, (decimal)amax, ainc, ah);
            b = MakeNum((decimal)bmin, (decimal)bmax, binc, bh);
            c = MakeNum((decimal)cmin, (decimal)cmax, cinc, ch);
            p.Controls.Add(new Label { Text = la, Width = 16, TextAlign = ContentAlignment.MiddleCenter }); p.Controls.Add(a);
            p.Controls.Add(new Label { Text = lb, Width = 16, TextAlign = ContentAlignment.MiddleCenter }); p.Controls.Add(b);
            p.Controls.Add(new Label { Text = lc, Width = 16, TextAlign = ContentAlignment.MiddleCenter }); p.Controls.Add(c);
            return p;
        }

        private FlowLayoutPanel Row2(out NumericUpDown a, string la, double amin, double amax, double ainc, double aval,
                                     out NumericUpDown b, string lb, double bmin, double bmax, double binc, double bval)
        {
            var p = new FlowLayoutPanel { Width = 320, AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
            a = MakeNum((decimal)amin, (decimal)amax, ainc, (s, e) => { }); a.Value = (decimal)aval;
            b = MakeNum((decimal)bmin, (decimal)bmax, binc, (s, e) => { }); b.Value = (decimal)bval;
            p.Controls.Add(new Label { Text = la, Width = 44, TextAlign = ContentAlignment.MiddleRight }); p.Controls.Add(a);
            p.Controls.Add(new Label { Text = lb, Width = 44, TextAlign = ContentAlignment.MiddleRight }); p.Controls.Add(b);
            return p;
        }

        private void PickColor(Action<Color> apply)
        {
            using (var dlg = new ColorDialog())
                if (dlg.ShowDialog() == DialogResult.OK) apply(dlg.Color);
        }

        // Načítanie obrázku ako textúry a jej namapovanie na model.
        private void LoadTexture()
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Filter = "Obrázky|*.png;*.jpg;*.jpeg;*.bmp;*.gif|Všetky súbory|*.*";
                if (dlg.ShowDialog() != DialogResult.OK) return;
                try
                {
                    // obrázok hneď skopírujeme do textúry a súbor uvoľníme
                    using (var img = Image.FromFile(dlg.FileName))
                        _renderer.Texture = new Texture(img);

                    chkTexture.Enabled = true;
                    chkTexture.Checked = true;     // po načítaní rovno zapni
                    _renderer.UseTexture = true;
                    lblTexInfo.Text = System.IO.Path.GetFileName(dlg.FileName);
                    lblTexInfo.ForeColor = Color.Black;
                    Recalc();
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Nepodarilo sa načítať obrázok:\n" + ex.Message,
                        "Textúra", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        // -------------------- stav <-> ovládacie prvky --------------------
        private double Step() => (double)nMoveStep.Value;
        private double Ang() => (double)nAngleStep.Value * Math.PI / 180.0;

        private void OnCamChanged(object s, EventArgs e)
        {
            if (_suppress) return;
            _cam.Position = new Vector3((double)nPosX.Value, (double)nPosY.Value, (double)nPosZ.Value);
            _cam.Yaw = (double)nYaw.Value * Math.PI / 180.0;
            _cam.Pitch = (double)nPitch.Value * Math.PI / 180.0;
            _cam.Roll = (double)nRoll.Value * Math.PI / 180.0;
            _cam.FovYdeg = (double)nFov.Value;
            _cam.Near = (double)nNear.Value;
            _cam.Far = (double)nFar.Value;
            Recalc();
        }

        private void OnModelChanged(object s, EventArgs e)
        {
            if (_suppress || _models.Count == 0) return;
            var m = _models[0];
            m.Position = new Vector3((double)nMx.Value, (double)nMy.Value, (double)nMz.Value);
            m.RotationDeg = new Vector3((double)nMrx.Value, (double)nMry.Value, (double)nMrz.Value);
            m.Scale = new Vector3((double)nMsx.Value, (double)nMsy.Value, (double)nMsz.Value);
            Recalc();
        }

        // zmena parametrov osvetlenia / materiálu
        private void OnLightChanged(object s, EventArgs e)
        {
            if (_suppress) return;
            _renderer.LightDir = new Vector3((double)nLx.Value, (double)nLy.Value, (double)nLz.Value);
            _renderer.AmbientStrength = (double)nAmb.Value;
            _renderer.DiffuseStrength = (double)nDif.Value;
            _renderer.SpecularStrength = (double)nSpec.Value;
            _renderer.Shininess = (double)nShin.Value;
            Recalc();
        }

        // bezpečné nastavenie hodnoty číselníka (orezanie do povoleného rozsahu,
        // inak by NumericUpDown.Value vyhodil výnimku)
        private static void SetNum(NumericUpDown n, double v)
        {
            decimal d = (decimal)v;
            if (d < n.Minimum) d = n.Minimum;
            if (d > n.Maximum) d = n.Maximum;
            n.Value = d;
        }

        private void SyncControlsFromState()
        {
            _suppress = true;
            // uhly kamery udržujeme v rozsahu (-360, 360), aby pasovali do číselníkov
            _cam.Yaw = WrapAngle(_cam.Yaw);
            _cam.Pitch = WrapAngle(_cam.Pitch);
            _cam.Roll = WrapAngle(_cam.Roll);

            SetNum(nPosX, _cam.Position.X);
            SetNum(nPosY, _cam.Position.Y);
            SetNum(nPosZ, _cam.Position.Z);
            SetNum(nYaw, _cam.Yaw * 180.0 / Math.PI);
            SetNum(nPitch, _cam.Pitch * 180.0 / Math.PI);
            SetNum(nRoll, _cam.Roll * 180.0 / Math.PI);
            SetNum(nFov, _cam.FovYdeg);
            SetNum(nNear, _cam.Near);
            SetNum(nFar, _cam.Far);
            if (_models.Count > 0)
            {
                var m = _models[0];
                SetNum(nMx, m.Position.X); SetNum(nMy, m.Position.Y); SetNum(nMz, m.Position.Z);
                SetNum(nMrx, m.RotationDeg.X); SetNum(nMry, m.RotationDeg.Y); SetNum(nMrz, m.RotationDeg.Z);
                SetNum(nMsx, m.Scale.X); SetNum(nMsy, m.Scale.Y); SetNum(nMsz, m.Scale.Z);
            }
            _suppress = false;
        }

        private static double WrapAngle(double a)
        {
            while (a > Math.PI) a -= 2 * Math.PI;
            while (a < -Math.PI) a += 2 * Math.PI;
            return a;
        }

        private void AfterCam()
        {
            SyncControlsFromState();
            Recalc();
        }

        // -------------------- scéna --------------------
        private void BuildScene()
        {
            _models.Clear();
            string name = cbModel != null ? cbModel.SelectedItem.ToString() : "Kocka";
            var model = ModelFactory.Create(name, _modelColor);
            _models.Add(model);
            SyncControlsFromState();
        }

        // -------------------- klávesy (šípky) --------------------
        // ProcessCmdKey zachytí šípky skôr, než ich spracuje zameraný číselník,
        // takže kamera reaguje vždy.
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Up: _cam.MoveForward(Step()); AfterCam(); return true;
                case Keys.Down: _cam.MoveForward(-Step()); AfterCam(); return true;
                case Keys.Left: _cam.MoveRight(-Step()); AfterCam(); return true;
                case Keys.Right: _cam.MoveRight(Step()); AfterCam(); return true;
                case Keys.PageUp: _cam.MoveUp(Step()); AfterCam(); return true;
                case Keys.PageDown: _cam.MoveUp(-Step()); AfterCam(); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void HookKeys()
        {
            // ponechané prázdne – pohyb šípkami rieši ProcessCmdKey vyššie
        }

        // -------------------- vykreslenie --------------------
        // Buffer má pevný rozmer plátna (850 x 760). Nič sa neprepočítava.
        private void EnsureBuffer()
        {
            if (_fb == null || _fb.Width != CanvasW || _fb.Height != CanvasH)
                _fb = new FastBitmap(CanvasW, CanvasH);
        }

        private void Recalc()
        {
            if (chkAuto != null && chkAuto.Checked) Render();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            // Odložíme prvé vykreslenie až za dokončenie layoutu (vtedy už má
            // plátno správnu veľkosť). BeginInvoke zaradí akciu na koniec fronty.
            BeginInvoke((Action)(() => Render()));
        }

        private void Render()
        {
            EnsureBuffer();                       // buffer vždy = veľkosť plátna
            _renderer.Render(_fb, _cam, _models);
            _canvas.Image = _fb.ToBitmap();
            _canvas.Invalidate();
        }
    }
}
