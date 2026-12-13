using System.Diagnostics;
using Microsoft.Win32;

namespace Pult;

sealed partial class MainWindow
{
    Window Dialog(string name,double width,double height)
    {
        var dialog = new Window
        {
            Title = name, Owner = this, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = width, Height = Math.Min(SystemParameters.WorkArea.Height*.94,height), ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.None, Background = B(PanelColor), Foreground = B(White), FontFamily = FontFamily, FontSize = 13
        };
        var layout = new DockPanel();
        var bar = Pair(T(name,19,White,true),IconButton("close",dialog.Close,"Закрыть   Esc")).Space(22,16,16,15);
        bar.MouseLeftButtonDown += (_,e) => { if (e.ButtonState == MouseButtonState.Pressed) dialog.DragMove(); };
        DockPanel.SetDock(bar,Dock.Top); layout.Children.Add(bar);
        dialog.Content = Box(layout,PanelColor,0,0,"#494F59");
        dialog.PreviewKeyDown += (_,e) => { if (e.Key == Key.Escape) dialog.Close(); };
        dialog.Tag = layout;
        return dialog;
    }
    void AddDialog()
    {
        var d = Dialog("Добавить виджет",512,638);
        var layout = (DockPanel)d.Tag;
        var list = Stack();
        var results = Scroll(list.Space(22,0,14,16)).Space(0,0,8,12);
        var categories = Sensor.Catalog.Select(s => s.Category).Distinct().Prepend("Все группы").ToArray();
        int group = 0;
        void Filter(string text)
        {
            list.Children.Clear();
            results.ScrollToTop();
            string? heading = null;
            foreach (var s in Sensor.Catalog.Where(s => (group == 0 || s.Category == categories[group]) && s.Matches(text)))
            {
                if (heading != s.Category)
                {
                    heading = s.Category;
                    list.Children.Add(Caption(heading).Space(2,8,0,9));
                }
                var row = Split((0,I(s.Icon,20,s.Color).Space(4,0,14)),(-1,T(s.Name,14,White,true)),
                    (0,T(s.Label,12,Muted).Space(0,0,16)),(0,I("plus",18,Green)));
                var b = Btn(row,() =>
                {
                    d.Close(); Add(Widget.Create(s.Id,s.Frames ? Meter.Graph : Meter.Value));
                },null,FieldColor);
                b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Height = 46;
                list.Children.Add(b.Space(0,0,0,5));
            }
            if (list.Children.Count == 0) list.Children.Add(Paragraph("Ничего не найдено"));
        }
        var search = Entry("",Filter);
        var filter = Select(categories,0,i => { group = i; Filter(search.Text); });
        var top = Split((-1,Field("Поиск датчика",search).Space(0,0,10)),(195,Field("Группа",filter))).Space(22,0,22,10);
        DockPanel.SetDock(top,Dock.Top); layout.Children.Add(top);
        layout.Children.Add(results);
        Filter(""); d.Loaded += (_,_) => search.Focus(); d.ShowDialog();
    }

    void Choose(int i)
    {
        prefs.Active = i; undo.Clear(); redo.Clear(); lastGroup = "";
        checkpoint = Store.Pack(Layout); selected = Layout.Widgets.FirstOrDefault();
        Changed();
        if (page == 0 && profileBox.SelectedIndex == i &&
            profileBox.Items.Cast<string>().SequenceEqual(prefs.Profiles.Select(p => p.Name)))
        {
            inspector.ScrollToTop();
            Rebuild();
        }
        else Navigate(0);
        SyncOverlay(); Poll();
    }
    void Profiles()
    {
        var d = Dialog("Профили",425,475);
        var layout = (DockPanel)d.Tag;
        var name = new TextBox { MaxLength = 60, Text = Layout.Name };
        var error = T("",12,Sensor.Orange);
        var controls = Stack().Space(22,0,22,20);
        controls.Children.Add(Field("Название",name));
        bool Valid(bool rename)
        {
            var text = name.Text.Trim();
            if (text.Length == 0) { error.Text = "Введите название"; return false; }
            if (prefs.Profiles.Any(p => (!rename || p!=Layout) && p.Name.Equals(text,StringComparison.OrdinalIgnoreCase)))
            { error.Text = "Такое имя уже есть. Укажите другое."; return false; }
            if (!rename && prefs.Profiles.Count>=64) { error.Text="Достигнут предел в 64 профиля"; return false; }
            return true;
        }
        void ActionRow(string title,string icon,Action click,string color=White)
        {
            var b = Btn(Row(I(icon,17,color),T(title,13,color,true).Space(10)),click,null,FieldColor);
            b.Height = 39; b.HorizontalContentAlignment = HorizontalAlignment.Left;
            controls.Children.Add(b.Space(0,0,0,7));
        }
        void Create(bool copy)
        {
            if (name.Text.Trim()==Layout.Name)
            {
                var suffix = copy ? " · копия" : "";
                name.Text = copy ? Layout.Name[..Math.Min(50,Layout.Name.Length)] + suffix : "Профиль " + (prefs.Profiles.Count + 1);
            }
            if (!Valid(false)) return;
            var p = copy ? Store.Unpack<Profile>(Store.Pack(Layout)) : new Profile();
            p.Name = name.Text.Trim(); prefs.Profiles.Add(p); d.Close(); Choose(prefs.Profiles.Count-1);
        }
        ActionRow("Переименовать","text",() =>
        {
            if (!Valid(true)) return;
            Layout.Name = name.Text.Trim(); d.Close(); Choose(prefs.Active);
        });
        ActionRow("Создать пустой профиль","plus",() => Create(false),Green);
        ActionRow("Дублировать профиль","copy",() => Create(true));
        ActionRow("Импортировать из JSON","down",() =>
        {
            var dialog = new OpenFileDialog { Filter = "Профиль PULT|*.json" };
            if (dialog.ShowDialog(d)!=true) return;
            try
            {
                var profile = Store.Unpack<Profile>(Store.Read(dialog.FileName, 1024*1024));
                profile.Validate();
                name.Text = profile.Name;
                if (prefs.Profiles.Any(p=>p.Name==profile.Name))
                    name.Text = profile.Name[..Math.Min(47,profile.Name.Length)]+" · "+DateTime.Now.ToString("HHmmss");
                if (!Valid(false)) return;
                profile.Name = name.Text.Trim();
                if (profile.Widgets.Any(w => (w.Info.Host && w.Input.Trim()!="") || w.Source == Source.Counter)
                    && MessageBox.Show(d,"Профиль запрашивает пинг внешнего узла или локальные счётчики Windows. Разрешить чтение?",
                        "Источники профиля",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes) return;
                prefs.Profiles.Add(profile); d.Close(); Choose(prefs.Profiles.Count-1);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
            { error.Text="Не удалось прочитать профиль"; }
        });
        ActionRow("Экспортировать в JSON","up",()=>
        {
            var save = new SaveFileDialog { Filter = "Профиль PULT|*.json", FileName = "Pult.json" };
            if (save.ShowDialog(d)!=true) return;
            try { Store.Save(save.FileName,Store.Pack(Layout)); d.Close(); Notify("Профиль экспортирован"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { error.Text="Не удалось сохранить профиль"; }
        });
        ActionRow("Удалить профиль","trash",() =>
        {
            if (prefs.Profiles.Count == 1) { error.Text="Оставьте хотя бы один профиль"; return; }
            if (MessageBox.Show(d,$"Удалить профиль «{Layout.Name}»?","Удаление",MessageBoxButton.YesNo,
                    MessageBoxImage.Question)!=MessageBoxResult.Yes) return;
            prefs.Profiles.RemoveAt(prefs.Active); d.Close(); Choose(0);
        },Sensor.Pink);
        controls.Children.Add(error); layout.Children.Add(Scroll(controls));
        d.Loaded += (_,_) => { name.Focus(); name.SelectAll(); }; d.ShowDialog();
    }
    void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(Store.Folder);
            Process.Start(new ProcessStartInfo(Store.Folder){ UseShellExecute=true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        { Notify("Не удалось открыть папку"); }
    }
}
