using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

internal static class App
{
    [STAThread]
    public static int Main(string[] args)
    {
        if(args.Length==4 && args[0]=="--process") {
            try {
                VideoJob.Run(args[1],args[2],int.Parse(args[3]),(_,_)=>{},CancellationToken.None).GetAwaiter().GetResult();
                return 0;
            } catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
        var app=new Application();
        app.Run(new MainWindow());
        return 0;
    }
}

internal sealed class MainWindow : Window
{
    private readonly TextBlock fileLabel, status;
    private readonly Button choose, start, cancel;
    private readonly ComboBox size;
    private readonly ProgressBar progress;
    private CancellationTokenSource? active;
    private string? file;
    private bool closing;

    public MainWindow()
    {
        Title="Anime Upscale"; Width=720; Height=585; MinWidth=560; MinHeight=530;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        Background=new SolidColorBrush(Color.FromRgb(241,244,249));
        var root=(Grid)XamlReader.Parse("""
        <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" Margin="36,24" TextElement.FontFamily="Segoe UI" TextElement.Foreground="#18283E">
          <Grid.Resources>
            <Style TargetType="Button"><Setter Property="Padding" Value="18,9"/><Setter Property="FontSize" Value="14"/><Setter Property="Cursor" Value="Hand"/><Setter Property="Background" Value="#FFFFFF"/><Setter Property="BorderBrush" Value="#ACB9C9"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Button"><Border x:Name="box" Background="{TemplateBinding Background}" CornerRadius="7" BorderThickness="1" BorderBrush="{TemplateBinding BorderBrush}" Padding="{TemplateBinding Padding}"><ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/></Border><ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="box" Property="Opacity" Value=".83"/></Trigger><Trigger Property="IsEnabled" Value="False"><Setter TargetName="box" Property="Opacity" Value=".48"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
          </Grid.Resources>
          <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="*"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
          <StackPanel><TextBlock Text="Anime Upscale" FontSize="32" FontWeight="SemiBold"/><TextBlock Text="Улучшение видео на вашей видеокарте" FontSize="15" Foreground="#50617A" Margin="0,3,0,18"/></StackPanel>
          <Border Grid.Row="1" CornerRadius="12" Background="White" Padding="22"><StackPanel>
            <TextBlock Text="Исходное видео" FontWeight="SemiBold" FontSize="16"/>
            <Border x:Name="dropArea" Background="#F0F5F9" CornerRadius="8" Padding="14" Margin="0,9,0,18"><DockPanel><Button x:Name="choose" DockPanel.Dock="Right" Content="Выбрать файл" Margin="10,0,0,0"/><TextBlock x:Name="fileLabel" VerticalAlignment="Center" Text="Перетащите видео сюда" TextTrimming="CharacterEllipsis"/></DockPanel></Border>
            <TextBlock Text="Разрешение на выходе" FontWeight="SemiBold" FontSize="16"/>
            <ComboBox x:Name="size" Margin="0,9,0,0" Padding="9" SelectedIndex="0" FontSize="15"><ComboBoxItem>1440p · QHD</ComboBoxItem><ComboBoxItem>2160p · 4K UHD</ComboBoxItem></ComboBox>
            <TextBlock Text="MP4 · H.264 · звук AAC · исходные пропорции" Foreground="#50617A" Margin="0,10,0,0" TextWrapping="Wrap"/>
          </StackPanel></Border>
          <StackPanel Grid.Row="2" Margin="0,17,0,0"><TextBlock x:Name="status" Text="Выберите видео для обработки." TextWrapping="Wrap"/><ProgressBar x:Name="progress" Height="5" Margin="0,9,0,14" Foreground="#007B71"/>
            <StackPanel Orientation="Horizontal"><Button x:Name="start" Content="Улучшить видео" Background="#006D64" BorderBrush="#006D64" Foreground="White" IsEnabled="False"/><Button x:Name="cancel" Content="Отменить" Margin="8,0,0,0" Visibility="Collapsed"/></StackPanel>
          </StackPanel>
        </Grid>
        """);
        Content=root;
        fileLabel=(TextBlock)root.FindName("fileLabel"); status=(TextBlock)root.FindName("status");
        choose=(Button)root.FindName("choose"); start=(Button)root.FindName("start");
        cancel=(Button)root.FindName("cancel"); size=(ComboBox)root.FindName("size");
        progress=(ProgressBar)root.FindName("progress");
        AllowDrop=true;
        DragOver+=(_,e)=>{e.Effects=active==null && e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;};
        Drop+=(_,e)=>{if(active==null && e.Data.GetData(DataFormats.FileDrop) is string[] {Length:1} paths && File.Exists(paths[0])) SelectFile(paths[0]);};
        choose.Click+=(_,_)=>{
            var dlg=new OpenFileDialog{Filter="Видео|*.mp4;*.mkv;*.ts;*.m2ts;*.mov;*.avi;*.webm|Все файлы|*.*"};
            if(dlg.ShowDialog(this)==true) SelectFile(dlg.FileName);
        };
        start.Click+=async (_,_)=>await Export();
        cancel.Click+=(_,_)=>active?.Cancel();
        Closing+=(_,e)=>{if(active!=null){e.Cancel=true;closing=true;active.Cancel();}};
    }

    private void SelectFile(string path)
    {
        file=path;
        fileLabel.Text=Path.GetFileName(path); fileLabel.ToolTip=path;
        progress.Value=0; start.IsEnabled=true; status.Text="Готово к обработке.";
    }

    private async Task Export()
    {
        if(file==null || active!=null) return;
        int height=size.SelectedIndex==0?1440:2160;
        var save=new SaveFileDialog { Filter="Видео MP4|*.mp4", InitialDirectory=Path.GetDirectoryName(file),
            FileName=$"{Path.GetFileNameWithoutExtension(file)}-{height}p.mp4", OverwritePrompt=false };
        if(save.ShowDialog(this)!=true) return;
        var src=file; var dst=save.FileName;
        active=new(); var token=active.Token;
        choose.IsEnabled=size.IsEnabled=start.IsEnabled=false; cancel.Visibility=Visibility.Visible;
        progress.Value=0; status.Text="Чтение видео и подготовка видеокарты…";
        try {
            await Task.Run(()=>VideoJob.Run(src,dst,height,(p,text)=>Dispatcher.Invoke(()=>{progress.Value=p;status.Text=text;}),token));
            progress.Value=100;status.Text="Сохранено: "+dst;
        } catch(Exception ex) {
            status.Text=token.IsCancellationRequested?"Обработка отменена.":"Не удалось улучшить видео.";
            if(!token.IsCancellationRequested) MessageBox.Show(this,ex.Message,"Anime Upscale",MessageBoxButton.OK,MessageBoxImage.Warning);
        } finally {
            active.Dispose();active=null;
            choose.IsEnabled=size.IsEnabled=start.IsEnabled=true;cancel.Visibility=Visibility.Collapsed;
            if(closing) Close();
        }
    }
}
