// 3esas - interface : icone de la barre des taches (WinForms NotifyIcon) et fenetre WPF construite en code.
//
// Direction (passe unslop)
//   Produit    : 3esas surveille un PC Windows (persistance, comptes, ports, protections) et previent son proprietaire, sans jamais agir.
//   Caractere  : vigilant, discret, exact.
//   Monde      : la veille de nuit - un registre de garde, des instruments, une seule lampe allumee.
//   Moment     : le detail d'une alerte lu comme une entree de registre : avant -> apres, les lignes changees barrees / marquees.
//   Signature  : la marque "sentinelle" (anneau + point) coloree selon la pire alerte non lue, dans la barre des taches et l'en-tete.
//
// Chrome : rampe graphite neutre, trois roles de texte, un seul accent (#5B95F5) reserve au focus et a la selection.
// Le bouton principal est blanc casse sur texte sombre. Grille de 4 px, rayons imbriques, poids 400/500.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Dessin = System.Drawing;
using Forms = System.Windows.Forms;
using Couleur = System.Windows.Media.Color;
using Pinceau = System.Windows.Media.SolidColorBrush;

namespace Esas
{
    static class Theme
    {
        // Rampe graphite
        public static readonly Pinceau Profond = P(0x0F, 0x0F, 0x10);
        public static readonly Pinceau Fond = P(0x14, 0x14, 0x15);
        public static readonly Pinceau Carte = P(0x19, 0x19, 0x1B);
        public static readonly Pinceau Releve = P(0x23, 0x23, 0x25);
        public static readonly Pinceau Survol = P(0x2B, 0x2B, 0x2E);
        public static readonly Pinceau Trait = P(0x26, 0x26, 0x28);
        public static readonly Pinceau Texte = P(0xED, 0xED, 0xED);
        public static readonly Pinceau Secondaire = P(0xA1, 0xA1, 0xA6);
        public static readonly Pinceau Discret = P(0x85, 0x85, 0x8B);
        public static readonly Pinceau PrincipalSurvol = P(0xD6, 0xD6, 0xD8);
        // Un seul accent
        public static readonly Pinceau Accent = P(0x5B, 0x95, 0xF5);
        // Couleurs de sens (gravite), attenuees pour la rampe
        public static readonly Pinceau Critique = P(0xE5, 0x48, 0x4D);
        public static readonly Pinceau Attention = P(0xD9, 0xA2, 0x3A);
        public static readonly Pinceau Ok = P(0x4C, 0xC3, 0x8A);

        public static readonly FontFamily Interface = new FontFamily("Segoe UI");
        public static readonly FontFamily Mono = new FontFamily("Cascadia Mono, Consolas");

        static Pinceau P(byte r, byte g, byte b)
        {
            var p = new Pinceau(Couleur.FromRgb(r, g, b));
            p.Freeze();
            return p;
        }

        public static Pinceau DeGravite(Gravite g)
        {
            return g == Gravite.Critique ? Critique : g == Gravite.Attention ? Attention : Discret;
        }

        public static Pinceau Etat(Gravite? pire)
        {
            return pire == null ? Ok : pire.Value == Gravite.Critique ? Critique : pire.Value == Gravite.Attention ? Attention : Ok;
        }

        // Bouton : survol = pas de surface, focus clavier = trait d'accent.
        static ControlTemplate ModeleBouton(Brush survol, double rayon)
        {
            var t = new ControlTemplate(typeof(Button));
            var bord = new FrameworkElementFactory(typeof(Border), "fond");
            bord.SetValue(Border.CornerRadiusProperty, new CornerRadius(rayon));
            bord.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            bord.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            bord.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            bord.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            bord.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            bord.AppendChild(cp);
            t.VisualTree = bord;
            var s = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            s.Setters.Add(new Setter(Border.BackgroundProperty, survol, "fond"));
            t.Triggers.Add(s);
            var appui = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            appui.Setters.Add(new Setter(UIElement.OpacityProperty, 0.88));
            t.Triggers.Add(appui);
            var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focus.Setters.Add(new Setter(Border.BorderBrushProperty, Accent, "fond"));
            t.Triggers.Add(focus);
            var inactif = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            inactif.Setters.Add(new Setter(UIElement.OpacityProperty, 0.4));
            t.Triggers.Add(inactif);
            return t;
        }

        static ControlTemplate modelePrincipal, modeleSecondaire, modeleSegment;

        public static Button Bouton(string texte, bool principal)
        {
            if (modelePrincipal == null)
            {
                modelePrincipal = ModeleBouton(PrincipalSurvol, 8);
                modeleSecondaire = ModeleBouton(Survol, 8);
            }
            var b = new Button();
            b.Content = texte;
            b.Template = principal ? modelePrincipal : modeleSecondaire;
            b.Padding = new Thickness(12, 8, 12, 8);
            b.Margin = new Thickness(0, 0, 8, 0);
            b.FontWeight = FontWeights.Medium;
            b.Cursor = Cursors.Hand;
            b.Foreground = principal ? (Brush)Fond : Texte;
            b.Background = principal ? (Brush)Texte : Releve;
            b.BorderBrush = principal ? (Brush)Texte : Trait;
            b.BorderThickness = new Thickness(1);
            b.FocusVisualStyle = null;
            return b;
        }

        public static Button BoutonSegment(string texte)
        {
            if (modeleSegment == null) modeleSegment = ModeleBouton(Survol, 6);
            var b = new Button();
            b.Content = texte;
            b.Template = modeleSegment;
            b.Padding = new Thickness(12, 4, 12, 4);
            b.Cursor = Cursors.Hand;
            b.BorderThickness = new Thickness(1);
            b.FocusVisualStyle = null;
            return b;
        }

        // Champ de saisie : le TextBox est sans bord, l'encadre porte le rayon et le focus.
        public static Border Saisie(TextBox t, bool multiligne)
        {
            t.Background = Brushes.Transparent;
            t.Foreground = Texte;
            t.BorderThickness = new Thickness(0);
            t.CaretBrush = Texte;
            t.SelectionBrush = Accent;
            t.Padding = new Thickness(0);
            if (multiligne)
            {
                t.AcceptsReturn = true;
                t.TextWrapping = TextWrapping.Wrap;
                t.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            }
            var cadre = new Border
            {
                Background = Releve,
                BorderBrush = Trait,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 6, 8, 6),
                Child = t
            };
            var style = new Style(typeof(Border));
            var focus = new Trigger { Property = UIElement.IsKeyboardFocusWithinProperty, Value = true };
            focus.Setters.Add(new Setter(Border.BorderBrushProperty, Accent));
            style.Triggers.Add(focus);
            cadre.Style = style;
            return cadre;
        }

        public static TextBlock Texte_(string texte, double taille, Brush couleur)
        {
            return new TextBlock { Text = texte, FontSize = taille, Foreground = couleur, TextWrapping = TextWrapping.Wrap };
        }

        public static Style StyleLigneListe()
        {
            var modele = new ControlTemplate(typeof(ListBoxItem));
            var fond = new FrameworkElementFactory(typeof(Border), "fond");
            fond.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            fond.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            fond.SetValue(Border.PaddingProperty, new Thickness(12, 8, 12, 8));
            fond.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 0, 2));
            fond.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            fond.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
            fond.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            modele.VisualTree = fond;
            var survol = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            survol.Setters.Add(new Setter(Border.BackgroundProperty, Releve, "fond"));
            modele.Triggers.Add(survol);
            var sel = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
            sel.Setters.Add(new Setter(Border.BackgroundProperty, Survol, "fond"));
            sel.Setters.Add(new Setter(Border.BorderBrushProperty, Trait, "fond"));
            modele.Triggers.Add(sel);
            var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focus.Setters.Add(new Setter(Border.BorderBrushProperty, Accent, "fond"));
            modele.Triggers.Add(focus);
            var style = new Style(typeof(ListBoxItem));
            style.Setters.Add(new Setter(Control.TemplateProperty, modele));
            style.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));
            style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            return style;
        }

        public static Style StyleCase()
        {
            var t = new ControlTemplate(typeof(CheckBox));
            var pile = new FrameworkElementFactory(typeof(StackPanel));
            pile.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            pile.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
            var boite = new FrameworkElementFactory(typeof(Border), "boite");
            boite.SetValue(FrameworkElement.WidthProperty, 16.0);
            boite.SetValue(FrameworkElement.HeightProperty, 16.0);
            boite.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            boite.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            boite.SetValue(Border.BorderBrushProperty, Discret);
            boite.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            boite.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            var coche = new FrameworkElementFactory(typeof(Path), "coche");
            coche.SetValue(Path.DataProperty, Geometry.Parse("M3.5,8 L6.5,11 L12,5"));
            coche.SetValue(Shape.StrokeProperty, Fond);
            coche.SetValue(Shape.StrokeThicknessProperty, 1.75);
            coche.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
            boite.AppendChild(coche);
            pile.AppendChild(boite);
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 0, 0, 0));
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            pile.AppendChild(cp);
            t.VisualTree = pile;
            var survol = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            survol.Setters.Add(new Setter(Border.BorderBrushProperty, Texte, "boite"));
            t.Triggers.Add(survol);
            var coche_ = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
            coche_.Setters.Add(new Setter(Border.BackgroundProperty, Texte, "boite"));
            coche_.Setters.Add(new Setter(Border.BorderBrushProperty, Texte, "boite"));
            coche_.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "coche"));
            t.Triggers.Add(coche_);
            var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focus.Setters.Add(new Setter(Border.BorderBrushProperty, Accent, "boite"));
            t.Triggers.Add(focus);
            var style = new Style(typeof(CheckBox));
            style.Setters.Add(new Setter(Control.TemplateProperty, t));
            style.Setters.Add(new Setter(Control.ForegroundProperty, Texte));
            style.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));
            style.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));
            return style;
        }

        // Barres de defilement fines et sombres (le modele Track/Thumb n'est exprimable qu'en XAML : lu a l'execution).
        public static Style StyleDefilement()
        {
            const string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>" +
                "<Setter Property='Width' Value='10'/><Setter Property='MinWidth' Value='10'/><Setter Property='Background' Value='Transparent'/>" +
                "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>" +
                "<Track x:Name='PART_Track' IsDirectionReversed='True'><Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'>" +
                "<Border x:Name='b' CornerRadius='3' Background='#3A3A3D' Margin='2'/>" +
                "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#55555A'/></Trigger>" +
                "<Trigger Property='IsDragging' Value='True'><Setter TargetName='b' Property='Background' Value='#6A6A70'/></Trigger></ControlTemplate.Triggers>" +
                "</ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track>" +
                "<ControlTemplate.Triggers><Trigger Property='Orientation' Value='Horizontal'><Setter TargetName='PART_Track' Property='IsDirectionReversed' Value='False'/></Trigger></ControlTemplate.Triggers>" +
                "</ControlTemplate></Setter.Value></Setter>" +
                "<Style.Triggers><Trigger Property='Orientation' Value='Horizontal'><Setter Property='Width' Value='Auto'/><Setter Property='MinWidth' Value='0'/>" +
                "<Setter Property='Height' Value='10'/><Setter Property='MinHeight' Value='10'/></Trigger></Style.Triggers></Style>";
            return (Style)XamlReader.Parse(xaml);
        }

        // Marque "sentinelle" : anneau + point.
        public static Grid Marque(double taille, out Ellipse anneau, out Ellipse point)
        {
            var g = new Grid { Width = taille, Height = taille };
            anneau = new Ellipse { StrokeThickness = taille / 6, Stroke = Ok };
            point = new Ellipse { Width = taille / 3, Height = taille / 3, Fill = Ok };
            g.Children.Add(anneau);
            g.Children.Add(point);
            return g;
        }
    }

    // Groupe de boutons a choix unique (onglets, filtres).
    sealed class Segments : Border
    {
        readonly List<Button> boutons = new List<Button>();
        public event Action<int> Choisi;

        public Segments(params string[] noms)
        {
            Background = Theme.Releve;
            BorderBrush = Theme.Trait;
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(8);
            Padding = new Thickness(2);
            var pile = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < noms.Length; i++)
            {
                Button b = Theme.BoutonSegment(noms[i]);
                int n = i;
                b.Click += delegate { Activer(n); Action<int> h = Choisi; if (h != null) h(n); };
                boutons.Add(b);
                pile.Children.Add(b);
            }
            Child = pile;
            Activer(0);
        }

        public void Activer(int n)
        {
            for (int i = 0; i < boutons.Count; i++)
            {
                bool actif = i == n;
                boutons[i].Background = actif ? (Brush)Theme.Survol : Brushes.Transparent;
                boutons[i].BorderBrush = actif ? (Brush)Theme.Trait : Brushes.Transparent;
                boutons[i].Foreground = actif ? Theme.Texte : Theme.Secondaire;
                boutons[i].FontWeight = actif ? FontWeights.Medium : FontWeights.Normal;
            }
        }
    }

    // ------------------------------------------------------------ Icone de la barre des taches
    sealed class IconeBarre : IDisposable
    {
        readonly Moteur moteur;
        readonly System.Windows.Application app;
        readonly Forms.NotifyIcon icone;
        readonly Dessin.Icon vert, orange, rouge;
        FenetreAlertes fenetre;
        DateTime derniereBulle = DateTime.MinValue;
        int enAttente;
        Alerte pireEnAttente;
        readonly System.Windows.Threading.DispatcherTimer minuterieBulle;

        public IconeBarre(Moteur moteur, System.Windows.Application app)
        {
            this.moteur = moteur;
            this.app = app;
            vert = Dessiner(Dessin.Color.FromArgb(0x4C, 0xC3, 0x8A));
            orange = Dessiner(Dessin.Color.FromArgb(0xD9, 0xA2, 0x3A));
            rouge = Dessiner(Dessin.Color.FromArgb(0xE5, 0x48, 0x4D));
            icone = new Forms.NotifyIcon();
            icone.Icon = vert;
            icone.Text = "3esas";
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Ouvrir 3esas", null, delegate { OuvrirFenetre(); });
            menu.Items.Add("Analyser maintenant", null, delegate { moteur.AnalyserTout(); });
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Quitter 3esas", null, delegate { Quitter(); });
            icone.ContextMenuStrip = menu;
            icone.DoubleClick += delegate { OuvrirFenetre(); };
            icone.BalloonTipClicked += delegate { OuvrirFenetre(); };
            icone.Visible = true;
            minuterieBulle = new System.Windows.Threading.DispatcherTimer();
            minuterieBulle.Interval = TimeSpan.FromSeconds(8);
            minuterieBulle.Tick += delegate { minuterieBulle.Stop(); MontrerBulleGroupee(); };
            moteur.AlerteEmise += delegate (Alerte a) { app.Dispatcher.BeginInvoke(new Action(delegate { SurAlerte(a); })); };
            moteur.EtatChange += delegate { app.Dispatcher.BeginInvoke(new Action(Rafraichir)); };
        }

        // Marque sentinelle : disque sombre, anneau et point de la couleur d'etat.
        static Dessin.Icon Dessiner(Dessin.Color c)
        {
            using (var bmp = new Dessin.Bitmap(32, 32))
            {
                using (Dessin.Graphics g = Dessin.Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = Dessin.Drawing2D.SmoothingMode.AntiAlias;
                    g.Clear(Dessin.Color.Transparent);
                    using (var fond = new Dessin.SolidBrush(Dessin.Color.FromArgb(0x14, 0x14, 0x15)))
                        g.FillEllipse(fond, 1, 1, 30, 30);
                    using (var p = new Dessin.Pen(c, 4f))
                        g.DrawEllipse(p, 6, 6, 20, 20);
                    using (var plein = new Dessin.SolidBrush(c))
                        g.FillEllipse(plein, 12, 12, 8, 8);
                }
                return Dessin.Icon.FromHandle(bmp.GetHicon()); // conserve pendant toute la vie du programme
            }
        }

        public Dessin.Icon IconeCourante { get { return icone.Icon; } }

        void SurAlerte(Alerte a)
        {
            Rafraichir();
            Reglages r = moteur.LireReglages();
            if (a.Gravite == Gravite.Info) return;
            if (a.Gravite == Gravite.Attention && !r.NotifierAttention) return;
            if ((DateTime.Now - derniereBulle).TotalSeconds < 8)
            {
                enAttente++;
                if (pireEnAttente == null || a.Gravite > pireEnAttente.Gravite) pireEnAttente = a;
                if (!minuterieBulle.IsEnabled) minuterieBulle.Start();
                return;
            }
            Bulle("3esas · " + Noms.DeGravite(a.Gravite), a.Titre, a.Gravite);
        }

        void MontrerBulleGroupee()
        {
            if (enAttente == 0) return;
            if (enAttente == 1) Bulle("3esas · " + Noms.DeGravite(pireEnAttente.Gravite), pireEnAttente.Titre, pireEnAttente.Gravite);
            else Bulle("3esas", enAttente + " nouvelles alertes, la plus grave : " + Noms.DeGravite(pireEnAttente.Gravite), pireEnAttente.Gravite);
            enAttente = 0;
            pireEnAttente = null;
        }

        void Bulle(string titre, string texte, Gravite g)
        {
            derniereBulle = DateTime.Now;
            if (texte.Length > 200) texte = texte.Substring(0, 200) + "…";
            icone.ShowBalloonTip(8000, titre, texte, g == Gravite.Critique ? Forms.ToolTipIcon.Error : Forms.ToolTipIcon.Warning);
        }

        public void Rafraichir()
        {
            Gravite? pire = moteur.PireNonLue();
            icone.Icon = pire == null ? vert : pire.Value == Gravite.Critique ? rouge : pire.Value == Gravite.Attention ? orange : vert;
            DateTimeOffset? fin = moteur.FinApprentissage;
            string etat = !moteur.Pret ? "démarrage" : fin.HasValue && fin.Value > DateTimeOffset.Now ? "apprentissage" : "surveillance";
            string texte = "3esas · " + etat + (pire == null ? "" : " · alerte " + Noms.DeGravite(pire.Value) + " non lue");
            icone.Text = texte.Length > 63 ? texte.Substring(0, 63) : texte;
            if (fenetre != null) fenetre.Rafraichir();
        }

        public void OuvrirFenetre()
        {
            if (fenetre == null)
            {
                fenetre = new FenetreAlertes(moteur, this);
                fenetre.Closed += delegate { fenetre = null; GC.Collect(); };
                fenetre.Show();
            }
            if (fenetre.WindowState == WindowState.Minimized) fenetre.WindowState = WindowState.Normal;
            fenetre.Activate();
        }

        void Quitter()
        {
            var r = Forms.MessageBox.Show("Quitter 3esas ? La surveillance s'arrêtera jusqu'à la prochaine ouverture de session.",
                "3esas", Forms.MessageBoxButtons.YesNo, Forms.MessageBoxIcon.Question);
            if (r != Forms.DialogResult.Yes) return;
            Log.Info("Arrêt demandé depuis l'icône.");
            if (fenetre != null) fenetre.Close();
            app.Shutdown();
        }

        public void Dispose()
        {
            icone.Visible = false;
            icone.Dispose();
        }
    }

    // ------------------------------------------------------------ Fenetre principale
    sealed class FenetreAlertes : Window
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribut, ref int valeur, int taille);

        static readonly Regex LigneChamp = new Regex("^[a-z0-9]+=", RegexOptions.CultureInvariant);

        readonly Moteur moteur;
        readonly ListBox liste = new ListBox();
        readonly StackPanel detail = new StackPanel();
        readonly TextBlock etatTexte;
        readonly Ellipse marqueAnneau, marquePoint;
        readonly Grid panneauAlertes, panneauReglages;
        readonly CheckBox nonTraitees = new CheckBox();
        Gravite? filtre;
        string selection;
        bool remplissage;

        TextBox champChemins, champSeuil, champFenetre, champHeures;
        CheckBox caseNotifier;
        TextBlock texteApprentissage;

        public FenetreAlertes(Moteur moteur, IconeBarre barre)
        {
            this.moteur = moteur;
            Title = "3esas";
            Width = 1040; Height = 680; MinWidth = 800; MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Theme.Fond;
            Foreground = Theme.Texte;
            FontFamily = Theme.Interface;
            FontSize = 13;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            Resources.Add(typeof(CheckBox), Theme.StyleCase());
            try { Resources.Add(typeof(ScrollBar), Theme.StyleDefilement()); }
            catch (Exception ex) { Log.Erreur("Style des barres de défilement", ex); }
            try { Icon = Imaging.CreateBitmapSourceFromHIcon(barre.IconeCourante.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); }
            catch { }
            SourceInitialized += delegate { BarreTitreSombre(); };

            var racine = new DockPanel { Margin = new Thickness(24, 16, 24, 24) };

            // En-tete : marque sentinelle, nom, etat ; onglets a droite
            var entete = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
            DockPanel.SetDock(entete, Dock.Top);
            var onglets = new Segments("Alertes", "Réglages") { VerticalAlignment = VerticalAlignment.Center };
            onglets.Choisi += delegate (int n) { Onglet(n == 0); };
            DockPanel.SetDock(onglets, Dock.Right);
            entete.Children.Add(onglets);
            var identite = new StackPanel();
            var ligneNom = new StackPanel { Orientation = Orientation.Horizontal };
            Grid marque = Theme.Marque(16, out marqueAnneau, out marquePoint);
            marque.Margin = new Thickness(0, 0, 8, 0);
            marque.VerticalAlignment = VerticalAlignment.Center;
            ligneNom.Children.Add(marque);
            var nom = Theme.Texte_("3esas", 18, Theme.Texte);
            nom.FontWeight = FontWeights.Medium;
            ligneNom.Children.Add(nom);
            identite.Children.Add(ligneNom);
            etatTexte = Theme.Texte_("", 13, Theme.Secondaire);
            etatTexte.Margin = new Thickness(0, 4, 0, 0);
            identite.Children.Add(etatTexte);
            entete.Children.Add(identite);
            racine.Children.Add(entete);

            var contenu = new Grid();
            panneauAlertes = ConstruireAlertes();
            panneauReglages = ConstruireReglages();
            panneauReglages.Visibility = Visibility.Collapsed;
            contenu.Children.Add(panneauAlertes);
            contenu.Children.Add(panneauReglages);
            racine.Children.Add(contenu);
            Content = racine;
            Rafraichir();
        }

        void BarreTitreSombre()
        {
            try
            {
                IntPtr h = new WindowInteropHelper(this).Handle;
                int oui = 1;
                DwmSetWindowAttribute(h, 20, ref oui, 4);              // DWMWA_USE_IMMERSIVE_DARK_MODE
                int couleur = 0x00151414;                              // #141415 en COLORREF (0x00BBGGRR)
                DwmSetWindowAttribute(h, 35, ref couleur, 4);          // DWMWA_CAPTION_COLOR (Windows 11)
            }
            catch { }
        }

        void Onglet(bool alertes)
        {
            panneauAlertes.Visibility = alertes ? Visibility.Visible : Visibility.Collapsed;
            panneauReglages.Visibility = alertes ? Visibility.Collapsed : Visibility.Visible;
            if (!alertes) ChargerReglages();
        }

        static Border Carte(UIElement contenu, Thickness marge)
        {
            return new Border
            {
                Background = Theme.Carte,
                BorderBrush = Theme.Trait,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = marge,
                Child = contenu
            };
        }

        // ------------------------------------------------------------ onglet Alertes
        Grid ConstruireAlertes()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 320 });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 340 });

            var gauche = new DockPanel();
            var outils = new DockPanel { Margin = new Thickness(0, 0, 0, 12), LastChildFill = false };
            DockPanel.SetDock(outils, Dock.Top);
            var filtres = new Segments("Toutes", "Critique", "Attention", "Info");
            filtres.Choisi += delegate (int n)
            {
                filtre = n == 0 ? (Gravite?)null : n == 1 ? Gravite.Critique : n == 2 ? Gravite.Attention : Gravite.Info;
                RemplirListe();
            };
            outils.Children.Add(filtres);
            nonTraitees.Content = "Non traitées";
            nonTraitees.Margin = new Thickness(16, 0, 0, 0);
            nonTraitees.VerticalAlignment = VerticalAlignment.Center;
            nonTraitees.Checked += delegate { RemplirListe(); };
            nonTraitees.Unchecked += delegate { RemplirListe(); };
            outils.Children.Add(nonTraitees);
            Button toutLu = Theme.Bouton("Tout marquer comme lu", false);
            toutLu.Margin = new Thickness(0);
            toutLu.Padding = new Thickness(12, 4, 12, 4);
            DockPanel.SetDock(toutLu, Dock.Right);
            toutLu.Click += delegate
            {
                var ids = new List<string>();
                foreach (Alerte a in moteur.Alertes()) ids.Add(a.Id);
                moteur.MarquerLues(ids);
            };
            outils.Children.Add(toutLu);
            gauche.Children.Add(outils);

            liste.Background = Brushes.Transparent;
            liste.BorderThickness = new Thickness(0);
            liste.Foreground = Theme.Texte;
            liste.Padding = new Thickness(0);
            liste.ItemContainerStyle = Theme.StyleLigneListe();
            ScrollViewer.SetHorizontalScrollBarVisibility(liste, ScrollBarVisibility.Disabled);
            liste.SelectionChanged += delegate
            {
                if (remplissage) return;
                var item = liste.SelectedItem as FrameworkElement;
                selection = item == null ? null : item.Tag as string;
                AfficherDetail();
                if (selection != null) moteur.MarquerLues(new[] { selection });
            };
            gauche.Children.Add(Carte(liste, new Thickness(4)));
            Grid.SetColumn(gauche, 0);
            g.Children.Add(gauche);

            var defil = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = detail };
            Border cadre = Carte(defil, new Thickness(20));
            Grid.SetColumn(cadre, 2);
            g.Children.Add(cadre);
            return g;
        }

        public void Rafraichir()
        {
            Gravite? pire = moteur.PireNonLue();
            marqueAnneau.Stroke = Theme.Etat(pire);
            marquePoint.Fill = Theme.Etat(pire);
            DateTimeOffset? fin = moteur.FinApprentissage;
            var parties = new List<string>();
            if (!moteur.Pret) parties.Add("Démarrage, lecture de la référence");
            else if (fin.HasValue && fin.Value > DateTimeOffset.Now)
                parties.Add("Apprentissage jusqu'au " + fin.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm") + ", les écarts sont notés sans alerte");
            else parties.Add("Surveillance active");
            if (!EsasApp.EstAdministrateur()) parties.Add("sans droits administrateur, journal Sécurité et tâches non lus");
            IList<string> manquants = moteur.JournauxIndisponibles;
            if (manquants.Count > 0) parties.Add("journaux inaccessibles : " + string.Join(", ", manquants));
            etatTexte.Text = string.Join(" · ", parties);
            RemplirListe();
            if (texteApprentissage != null) MajApprentissage();
        }

        void RemplirListe()
        {
            List<Alerte> toutes = moteur.Alertes();
            HashSet<string> lues = moteur.Lues();
            remplissage = true;
            try
            {
                liste.Items.Clear();
                FrameworkElement aSelectionner = null;
                int n = 0;
                for (int i = toutes.Count - 1; i >= 0 && n < 500; i--)
                {
                    Alerte a = toutes[i];
                    if (filtre.HasValue && a.Gravite != filtre.Value) continue;
                    if (nonTraitees.IsChecked == true && a.Statut != Statuts.Nouvelle) continue;
                    FrameworkElement ligne = Ligne(a, a.Statut == Statuts.Nouvelle && !lues.Contains(a.Id));
                    liste.Items.Add(ligne);
                    if (a.Id == selection) aSelectionner = ligne;
                    n++;
                }
                if (n == 0)
                {
                    var vide = Theme.Texte_(toutes.Count == 0 ? "Aucune alerte" : "Aucune alerte pour ce filtre", 13, Theme.Discret);
                    vide.Margin = new Thickness(12, 12, 12, 12);
                    vide.IsHitTestVisible = false;
                    liste.Items.Add(vide);
                }
                liste.SelectedItem = aSelectionner;
            }
            finally { remplissage = false; }
            AfficherDetail();
        }

        static FrameworkElement Ligne(Alerte a, bool nonLue)
        {
            var g = new Grid { Tag = a.Id };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var point = new Ellipse { Width = 8, Height = 8, Fill = Theme.DeGravite(a.Gravite), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 0, 0) };
            g.Children.Add(point);
            var textes = new StackPanel();
            var t = Theme.Texte_(a.Titre, 13, nonLue ? Theme.Texte : Theme.Secondaire);
            t.FontWeight = nonLue ? FontWeights.Medium : FontWeights.Normal;
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            t.TextWrapping = TextWrapping.NoWrap;
            textes.Children.Add(t);
            string statut = a.Statut == Statuts.Autorisee ? " · autorisée" : a.Statut == Statuts.Gardee ? " · gardée" : "";
            var meta = Theme.Texte_(a.Capteur + statut, 12, Theme.Discret);
            meta.TextTrimming = TextTrimming.CharacterEllipsis;
            meta.TextWrapping = TextWrapping.NoWrap;
            meta.Margin = new Thickness(0, 2, 0, 0);
            textes.Children.Add(meta);
            Grid.SetColumn(textes, 1);
            g.Children.Add(textes);
            var date = Theme.Texte_(a.Date.ToLocalTime().ToString("dd/MM HH:mm"), 12, Theme.Discret);
            date.FontFamily = Theme.Mono;
            date.Margin = new Thickness(12, 1, 0, 0);
            date.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(date, 2);
            g.Children.Add(date);
            return g;
        }

        // Le moment de l'ecran : l'alerte lue comme une entree de registre de garde.
        void AfficherDetail()
        {
            detail.Children.Clear();
            Alerte a = null;
            if (selection != null) a = moteur.Alertes().Find(delegate (Alerte x) { return x.Id == selection; });
            if (a == null)
            {
                detail.Children.Add(Theme.Texte_("Sélectionnez une alerte pour voir ce qui a changé", 13, Theme.Discret));
                return;
            }
            var meta = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            meta.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = Theme.DeGravite(a.Gravite), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            var m = Theme.Texte_(Noms.DeGravite(a.Gravite) + " · " + a.Categorie + " · " + a.Date.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss"), 12, Theme.Secondaire);
            m.FontFamily = Theme.Mono;
            meta.Children.Add(m);
            detail.Children.Add(meta);
            var titre = Theme.Texte_(a.Titre, 18, Theme.Texte);
            titre.FontWeight = FontWeights.Medium;
            detail.Children.Add(titre);
            var source = Theme.Texte_(a.Capteur, 13, Theme.Discret);
            source.Margin = new Thickness(0, 4, 0, 0);
            detail.Children.Add(source);

            Etiquette("Objet", 20);
            detail.Children.Add(Copiable(a.Objet));
            if (a.Avant != null || a.Apres != null)
            {
                Etiquette("Avant", 16);
                detail.Children.Add(Valeur(a.Avant, a.Apres, false, Theme.DeGravite(a.Gravite)));
                Etiquette("Après", 12);
                detail.Children.Add(Valeur(a.Apres, a.Avant, true, Theme.DeGravite(a.Gravite)));
            }
            if (!string.IsNullOrEmpty(a.Cause))
            {
                Etiquette("En cause", 16);
                detail.Children.Add(Copiable(a.Cause));
            }
            string statut = a.Statut == Statuts.Autorisee ? "Autorisée, entrée dans la référence" : a.Statut == Statuts.Gardee ? "Gardée comme alerte" : "Nouvelle";
            Etiquette("Statut", 16);
            detail.Children.Add(Theme.Texte_(statut, 13, Theme.Texte));

            var boutons = new WrapPanel { Margin = new Thickness(0, 24, 0, 0) };
            Button moi = Theme.Bouton("C'est moi / normal", true);
            Button garder = Theme.Bouton("Garder l'alerte", false);
            moi.IsEnabled = a.Statut != Statuts.Autorisee;
            garder.IsEnabled = a.Statut == Statuts.Nouvelle;
            string id = a.Id;
            moi.Click += delegate { moteur.Decider(id, true); };
            garder.Click += delegate { moteur.Decider(id, false); };
            boutons.Children.Add(moi);
            boutons.Children.Add(garder);
            detail.Children.Add(boutons);
            bool integrite = a.Cle != null && a.Cle.StartsWith("evt|integrite|", StringComparison.Ordinal);
            string aide = a.EstEcart
                ? "C'est moi / normal met la nouvelle valeur dans la référence, ce changement n'alertera plus"
                : integrite
                    ? "Une alerte d'auto-protection n'entre jamais dans la liste d'autorisation"
                    : "C'est moi / normal ajoute une règle, ce même événement n'alertera plus";
            var t = Theme.Texte_(aide, 12, Theme.Discret);
            t.Margin = new Thickness(0, 12, 0, 0);
            detail.Children.Add(t);
        }

        void Etiquette(string texte, double avant)
        {
            var e = Theme.Texte_(texte, 12, Theme.Discret);
            e.Margin = new Thickness(0, avant, 0, 4);
            detail.Children.Add(e);
        }

        static UIElement Copiable(string valeur)
        {
            var t = new TextBox
            {
                Text = valeur ?? "",
                IsReadOnly = true,
                Background = Brushes.Transparent,
                Foreground = Theme.Texte,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                TextWrapping = TextWrapping.Wrap,
                FontFamily = Theme.Mono,
                FontSize = 12,
                SelectionBrush = Theme.Accent,
                CaretBrush = Theme.Texte
            };
            return t;
        }

        // Valeur d'un ecart, ligne par ligne : ce qui a change est barre (avant) ou marque d'un trait (apres).
        static UIElement Valeur(string valeur, string autre, bool apres, Brush couleur)
        {
            var puits = new Border
            {
                Background = Theme.Profond,
                BorderBrush = Theme.Trait,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 8, 12, 8)
            };
            var pile = new StackPanel();
            puits.Child = pile;
            if (valeur == null)
            {
                pile.Children.Add(Theme.Texte_(apres ? "supprimé" : "absent", 12, Theme.Discret));
                return puits;
            }
            var autres = new HashSet<string>(StringComparer.Ordinal);
            if (autre != null) foreach (string l in autre.Split('\n')) autres.Add(l);
            foreach (string l in valeur.Split('\n'))
            {
                bool change = autre == null || !autres.Contains(l);
                var ligne = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                ligne.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
                ligne.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                if (change && apres)
                    ligne.Children.Add(new Border { Width = 2, Background = couleur, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(1) });
                var texte = new TextBlock { FontFamily = Theme.Mono, FontSize = 12, TextWrapping = TextWrapping.Wrap };
                Match mc = LigneChamp.Match(l);
                string cle = mc.Success ? l.Substring(0, mc.Length - 1) : null;
                string val = mc.Success ? l.Substring(mc.Length) : l;
                if (val.Length == 0) val = "-";
                Brush encre = !change ? Theme.Discret : apres ? (Brush)Theme.Texte : Theme.Secondaire;
                if (cle != null) texte.Inlines.Add(new System.Windows.Documents.Run(cle + "  ") { Foreground = Theme.Discret });
                var run = new System.Windows.Documents.Run(val) { Foreground = encre };
                if (change && !apres) run.TextDecorations = TextDecorations.Strikethrough;
                texte.Inlines.Add(run);
                Grid.SetColumn(texte, 1);
                ligne.Children.Add(texte);
                pile.Children.Add(ligne);
            }
            return puits;
        }

        // ------------------------------------------------------------ onglet Reglages
        Grid ConstruireReglages()
        {
            var g = new Grid();
            var defil = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var p = new StackPanel { MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 16, 0) };
            defil.Content = p;
            g.Children.Add(defil);

            Titre(p, "Chemins surveillés", true);
            Aide(p, "Un fichier ou un dossier par ligne, empreinte SHA-256 de chaque fichier. Les variables comme %ProgramFiles% sont acceptées. Les dossiers Démarrage sont toujours surveillés.");
            champChemins = new TextBox { FontFamily = Theme.Mono, FontSize = 12 };
            Border cChemins = Theme.Saisie(champChemins, true);
            cChemins.Height = 128;
            p.Children.Add(cChemins);

            Titre(p, "Échecs de connexion", false);
            Aide(p, "Une rafale d'échecs (événement 4625) produit une alerte Attention.");
            var ligne = new StackPanel { Orientation = Orientation.Horizontal };
            ligne.Children.Add(Libelle("Alerter à partir de"));
            champSeuil = new TextBox { Width = 40, TextAlignment = TextAlignment.Right };
            ligne.Children.Add(Petit(champSeuil));
            ligne.Children.Add(Libelle("échecs en"));
            champFenetre = new TextBox { Width = 40, TextAlignment = TextAlignment.Right };
            ligne.Children.Add(Petit(champFenetre));
            ligne.Children.Add(Libelle("minutes"));
            p.Children.Add(ligne);

            Titre(p, "Notifications", false);
            caseNotifier = new CheckBox { Content = "Notifier les alertes Attention" };
            p.Children.Add(caseNotifier);
            var n = Theme.Texte_("Les alertes Critique sont toujours notifiées, les alertes Info jamais", 12, Theme.Discret);
            n.Margin = new Thickness(24, 4, 0, 0);
            p.Children.Add(n);

            Titre(p, "Mode apprentissage", false);
            texteApprentissage = Theme.Texte_("", 13, Theme.Secondaire);
            texteApprentissage.Margin = new Thickness(0, 0, 0, 12);
            p.Children.Add(texteApprentissage);
            var ligneH = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            ligneH.Children.Add(Libelle("Durée"));
            champHeures = new TextBox { Width = 40, TextAlignment = TextAlignment.Right };
            ligneH.Children.Add(Petit(champHeures));
            ligneH.Children.Add(Libelle("heures"));
            p.Children.Add(ligneH);
            var boutonsA = new WrapPanel();
            Button terminer = Theme.Bouton("Terminer maintenant", false);
            terminer.Click += delegate { moteur.TerminerApprentissage(); };
            Button relancer = Theme.Bouton("Relancer", false);
            relancer.Click += delegate
            {
                if (MessageBox.Show(this, "Pendant l'apprentissage, les changements entrent dans la référence sans alerte. Continuer ?", "3esas",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes) moteur.RelancerApprentissage();
            };
            boutonsA.Children.Add(terminer);
            boutonsA.Children.Add(relancer);
            p.Children.Add(boutonsA);

            Titre(p, "Données", false);
            var dossier = Theme.Texte_(moteur.DossierDonnees, 12, Theme.Secondaire);
            dossier.FontFamily = Theme.Mono;
            p.Children.Add(dossier);
            var version = Theme.Texte_("Version " + EsasApp.Version, 12, Theme.Discret);
            version.Margin = new Thickness(0, 4, 0, 0);
            p.Children.Add(version);

            var boutons = new WrapPanel { Margin = new Thickness(0, 32, 0, 8) };
            Button enregistrer = Theme.Bouton("Enregistrer", true);
            enregistrer.Click += delegate { Enregistrer(); };
            Button exporter = Theme.Bouton("Exporter les alertes en CSV", false);
            exporter.Click += delegate { Exporter(); };
            boutons.Children.Add(enregistrer);
            boutons.Children.Add(exporter);
            p.Children.Add(boutons);
            return g;
        }

        static void Titre(StackPanel p, string texte, bool premier)
        {
            var t = Theme.Texte_(texte, 14, Theme.Texte);
            t.FontWeight = FontWeights.Medium;
            t.Margin = new Thickness(0, premier ? 0 : 32, 0, 4);
            p.Children.Add(t);
        }

        static void Aide(StackPanel p, string texte)
        {
            var t = Theme.Texte_(texte, 13, Theme.Secondaire);
            t.Margin = new Thickness(0, 0, 0, 12);
            p.Children.Add(t);
        }

        static TextBlock Libelle(string texte)
        {
            var t = Theme.Texte_(texte, 13, Theme.Texte);
            t.VerticalAlignment = VerticalAlignment.Center;
            t.Margin = new Thickness(0, 0, 8, 0);
            return t;
        }

        static Border Petit(TextBox t)
        {
            t.FontFamily = Theme.Mono;
            Border b = Theme.Saisie(t, false);
            b.Margin = new Thickness(0, 0, 8, 0);
            return b;
        }

        void ChargerReglages()
        {
            Reglages r = moteur.LireReglages();
            champChemins.Text = string.Join(Environment.NewLine, r.Chemins);
            champSeuil.Text = r.SeuilEchecs.ToString(CultureInfo.InvariantCulture);
            champFenetre.Text = r.FenetreEchecsMinutes.ToString(CultureInfo.InvariantCulture);
            champHeures.Text = r.ApprentissageHeures.ToString(CultureInfo.InvariantCulture);
            caseNotifier.IsChecked = r.NotifierAttention;
            MajApprentissage();
        }

        void MajApprentissage()
        {
            DateTimeOffset? fin = moteur.FinApprentissage;
            texteApprentissage.Text = fin.HasValue && fin.Value > DateTimeOffset.Now
                ? "En cours jusqu'au " + fin.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm") + " : les écarts entrent dans la référence sans alerte"
                : "Terminé : chaque écart avec la référence produit une alerte";
        }

        void Enregistrer()
        {
            Reglages r = moteur.LireReglages();
            r.Chemins.Clear();
            foreach (string l in champChemins.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                if (l.Trim().Length > 0 && !r.Chemins.Contains(l.Trim())) r.Chemins.Add(l.Trim());
            int v;
            if (int.TryParse(champSeuil.Text.Trim(), out v)) r.SeuilEchecs = Reglages.Borner(v, 2, 100);
            if (int.TryParse(champFenetre.Text.Trim(), out v)) r.FenetreEchecsMinutes = Reglages.Borner(v, 1, 1440);
            if (int.TryParse(champHeures.Text.Trim(), out v)) r.ApprentissageHeures = Reglages.Borner(v, 0, 720);
            r.NotifierAttention = caseNotifier.IsChecked == true;
            try
            {
                moteur.EnregistrerReglages(r);
                ChargerReglages();
                MessageBox.Show(this, "Réglages enregistrés", "3esas", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Log.Erreur("Enregistrement des réglages", ex);
                MessageBox.Show(this, "Impossible d'enregistrer : " + ex.Message, "3esas", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        void Exporter()
        {
            var d = new Microsoft.Win32.SaveFileDialog();
            d.FileName = "alertes-3esas-" + DateTime.Now.ToString("yyyyMMdd") + ".csv";
            d.Filter = "CSV (*.csv)|*.csv";
            if (d.ShowDialog(this) != true) return;
            try
            {
                moteur.ExporterCsv(d.FileName);
                MessageBox.Show(this, "Alertes exportées", "3esas", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Log.Erreur("Export CSV", ex);
                MessageBox.Show(this, "Export impossible : " + ex.Message, "3esas", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
