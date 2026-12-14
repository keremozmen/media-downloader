using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MediaDownloader;

internal sealed class SongSearchWindow:Window
{
    private readonly TextBox query=new(){MinWidth=240,Padding=new Thickness(10,7,10,7),MaxLength=200};
    private readonly Button search=new(){Content="Ara",Padding=new Thickness(15,7,15,7),Margin=new Thickness(8,0,0,0)};
    private readonly Button cancelSearch=new(){Content="Durdur",IsEnabled=false,Margin=new Thickness(6,0,0,0)};
    private readonly ListView results=new(){SelectionMode=SelectionMode.Single,HorizontalContentAlignment=HorizontalAlignment.Stretch};
    private readonly TextBlock status=new(){Text="Şarkı veya sanatçı adını yaz.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)};
    private readonly ComboBox format=new(){MinWidth=95},quality=new(){MinWidth=110};
    private readonly CheckBox permission=new(){Content="Seçtiğim içeriği indirme hakkım var.",Margin=new Thickness(0,10,0,8)};
    private readonly Button download=new(){Content="Seç ve indir",Padding=new Thickness(18,10,18,10),IsEnabled=false,FontWeight=FontWeights.SemiBold};
    private readonly Button preview=new(){Content="Kaynağı aç",IsEnabled=false,Padding=new Thickness(12,8,12,8),Margin=new Thickness(0,0,8,0)};
    private CancellationTokenSource? current;
    private bool closed;
    internal SongSearchResult? SelectedResult{get;private set;}
    internal string AudioFormat=>format.SelectedItem as string??"MP3";
    internal string AudioQuality=>quality.SelectedItem as string??"En iyi";
    internal SongSearchWindow(string folder,string defaultFormat,string defaultQuality)
    {
        Title="Media Downloader · Şarkı ara";Width=840;Height=590;MinWidth=580;MinHeight=430;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;ShowInTaskbar=false;
        var grid=new Grid{Margin=new Thickness(20)};
        grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        grid.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var heading=new StackPanel{Margin=new Thickness(0,0,0,14)};
        heading.Children.Add(new TextBlock{Text="Şarkı ara",FontSize=25,FontWeight=FontWeights.SemiBold});
        heading.Children.Add(new TextBlock{Text="YouTube · En fazla 15 sonuç · Şarkıyı seç ve tek tıkla indir.",Margin=new Thickness(0,4,0,0),TextWrapping=TextWrapping.Wrap});
        grid.Children.Add(heading);
        var searchRow=new DockPanel{LastChildFill=true};
        DockPanel.SetDock(cancelSearch,Dock.Right);searchRow.Children.Add(cancelSearch);
        DockPanel.SetDock(search,Dock.Right);searchRow.Children.Add(search);searchRow.Children.Add(query);
        Grid.SetRow(searchRow,1);grid.Children.Add(searchRow);
        System.Windows.Automation.AutomationProperties.SetName(query,"Şarkı veya sanatçı adı");
        Grid.SetRow(status,2);grid.Children.Add(status);
        var view=new GridView();
        view.Columns.Add(new GridViewColumn{Header="Şarkı / video",Width=365,DisplayMemberBinding=new System.Windows.Data.Binding(nameof(SongSearchResult.Title))});
        view.Columns.Add(new GridViewColumn{Header="Kanal / sanatçı",Width=220,DisplayMemberBinding=new System.Windows.Data.Binding(nameof(SongSearchResult.Channel))});
        view.Columns.Add(new GridViewColumn{Header="Süre",Width=80,DisplayMemberBinding=new System.Windows.Data.Binding(nameof(SongSearchResult.Duration))});
        results.View=view;
        System.Windows.Automation.AutomationProperties.SetName(results,"Şarkı arama sonuçları");
        Grid.SetRow(results,3);grid.Children.Add(results);
        var footer=new StackPanel{Margin=new Thickness(0,12,0,0)};
        footer.Children.Add(new TextBlock{Text="Kayıt: "+folder,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=folder});
        var settings=new WrapPanel{Margin=new Thickness(0,8,0,0)};
        settings.Children.Add(new TextBlock{Text="Format",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)});
        settings.Children.Add(format);
        settings.Children.Add(new TextBlock{Text="Kalite",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(16,0,8,0)});
        settings.Children.Add(quality);footer.Children.Add(settings);
        string[] formats={"MP3","M4A","OPUS","FLAC","WAV"};
        format.ItemsSource=formats;format.SelectedItem=formats.Contains(defaultFormat)?defaultFormat:"MP3";
        void UpdateQuality(string preferred)
        {
            string[] values=AudioFormat is "FLAC" or "WAV"?new[]{"En iyi"}:new[]{"En iyi","320 kbps","256 kbps","192 kbps","128 kbps"};
            quality.ItemsSource=values;quality.SelectedItem=values.Contains(preferred)?preferred:"En iyi";
        }
        UpdateQuality(defaultQuality);
        format.SelectionChanged+=(_,_)=>UpdateQuality(AudioQuality);
        footer.Children.Add(permission);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        buttons.Children.Add(preview);buttons.Children.Add(download);footer.Children.Add(buttons);
        Grid.SetRow(footer,4);grid.Children.Add(footer);Content=grid;
        void RefreshActions()
        {
            preview.IsEnabled=results.SelectedItem is SongSearchResult;
            download.IsEnabled=current==null && preview.IsEnabled && permission.IsChecked==true;
        }
        results.SelectionChanged+=(_,_)=>RefreshActions();
        permission.Checked+=(_,_)=>RefreshActions();permission.Unchecked+=(_,_)=>RefreshActions();
        search.Click+=async(_,_)=>await SearchAsync();
        query.KeyDown+=async(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;await SearchAsync();}};
        cancelSearch.Click+=(_,_)=>current?.Cancel();
        preview.Click+=(_,_)=>{
            if(results.SelectedItem is SongSearchResult item)
                try{Process.Start(new ProcessStartInfo(item.Url){UseShellExecute=true});}
                catch(Exception ex){status.Text=ex.Message;}
        };
        download.Click+=(_,_)=>{
            if(current!=null||permission.IsChecked!=true||results.SelectedItem is not SongSearchResult item)return;
            SelectedResult=item;DialogResult=true;
        };
        Closed+=(_,_)=>{closed=true;current?.Cancel();};
        Loaded+=(_,_)=>query.Focus();

        async Task SearchAsync()
        {
            if(current!=null||closed)return;
            if(query.Text.Trim().Length<2){status.Text="En az iki karakter yaz.";return;}
            using var cts=new CancellationTokenSource();current=cts;
            search.IsEnabled=query.IsEnabled=false;cancelSearch.IsEnabled=true;
            results.ItemsSource=null;permission.IsChecked=false;RefreshActions();
            try
            {
                var found=await Engine.SearchSongsAsync(query.Text,line=>Dispatcher.InvokeAsync(()=>{
                    if(!closed)status.Text=line;
                }),cts.Token);
                if(closed)return;
                results.ItemsSource=found;
                if(found.Count>0){results.SelectedIndex=0;status.Text=$"{found.Count} sonuç · Kaynağı ve şarkı sürümünü kontrol et.";}
                else status.Text="Sonuç bulunamadı. Sanatçı adıyla tekrar ara.";
            }
            catch(OperationCanceledException){if(!closed)status.Text="Arama durduruldu.";}
            catch(Exception ex){if(!closed)status.Text=ex.Message;}
            finally
            {
                current=null;
                if(!closed){search.IsEnabled=query.IsEnabled=true;cancelSearch.IsEnabled=false;RefreshActions();}
            }
        }
    }
}
