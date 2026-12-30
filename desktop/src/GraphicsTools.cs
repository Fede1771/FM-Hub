using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
namespace FmGraphicsStudio;

public sealed class BatchPortraitItem {
 public required string SourcePath {get;init;}
 public string FileName => Path.GetFileName(SourcePath);
 public string PreviewPath {get;set;}="";
 public string Status {get;set;}="Pendiente";
 public string ResourceId {get;set;}="";
 public bool Included {get;set;}=true;
 public string Error {get;set;}="";
}

public partial class MainWindow {
 internal Action<IEnumerable<string>>? _batchLoader;
 private Window ToolWindow(string title,UIElement content) => new(){Title=title+" · FMHub",Owner=this,Icon=Icon,Resources=new ResourceDictionary{MergedDictionaries={Resources}},FontFamily=FontFamily,FontSize=(double)FindResource("FontBody"),Width=900,Height=760,MinWidth=720,MinHeight=540,Background=(Brush)FindResource("WindowBrush"),Foreground=(Brush)FindResource("TextBrush"),Content=new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},WindowStartupLocation=WindowStartupLocation.CenterOwner};
 private static TextBlock CopyText(string text)=>new(){Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,10)};
 private static BitmapImage ToolImage(string path){var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.DecodePixelWidth=512;bitmap.UriSource=new Uri(path);bitmap.EndInit();bitmap.Freeze();return bitmap;}

 private static async Task<JsonElement> RunGraphicsJobAsync(string workDir,object request,int timeoutSeconds,Action<Process?> setWorker,CancellationToken token=default) {
  var folder=Path.Combine(workDir,Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(folder);
  var job=Path.Combine(folder,"job.json");
  await File.WriteAllTextAsync(job,JsonSerializer.Serialize(request),token);
  var exe=Path.Combine(AppContext.BaseDirectory,"analyzer","TouchlineBackend.exe");
  var start=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true};
  if(!File.Exists(exe)){var root=FindSourceRoot();start.FileName=Path.Combine(root,".venv","Scripts","python.exe");start.ArgumentList.Add(Path.Combine(root,"app_desktop.py"));}
  start.ArgumentList.Add("--graphics-job");
  start.ArgumentList.Add(job);
  var worker=Process.Start(start)??throw new IOException("No se pudo iniciar el procesador de imágenes.");
  setWorker(worker);
  using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
  timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
  try{await worker.WaitForExitAsync(timeout.Token);}
  catch{if(!worker.HasExited)worker.Kill(true);throw new IOException(token.IsCancellationRequested?"Operación cancelada.":"El procesamiento se canceló o superó el tiempo límite.");}
  finally{setWorker(null);}
  var result=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder,"result.json"))).RootElement.Clone();
  worker.Dispose();
  if(!result.GetProperty("ok").GetBoolean())throw new IOException(result.GetProperty("error").GetString());
  return result;
 }

 internal void PortraitsUnified_Click(object sender,RoutedEventArgs e)=>OpenPortraitsWindow(batchMode:false);
 private void Portrait_Click(object sender,RoutedEventArgs e)=>OpenPortraitsWindow(batchMode:false);
 internal void BatchPortraits_Click(object sender,RoutedEventArgs e)=>OpenPortraitsWindow(batchMode:true);

 private void OpenPortraitsWindow(bool batchMode) {
  var body=new StackPanel{Margin=new Thickness(20)};
  var title=CopyText("Preparar retratos");title.FontSize=(double)FindResource("FontHeading");title.FontWeight=FontWeights.SemiBold;
  var modeStyle=(Style)FindResource("Category");
  var singleTab=new RadioButton{Content="Una foto",Style=modeStyle,GroupName="PortraitMode",IsChecked=!batchMode};
  var batchTab=new RadioButton{Content="Varios en lote",Style=modeStyle,GroupName="PortraitMode",IsChecked=batchMode,Margin=new Thickness(8,0,0,0)};
  var modeBar=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,2,0,12)};
  modeBar.Children.Add(singleTab);modeBar.Children.Add(batchTab);
  body.Children.Add(title);body.Children.Add(modeBar);

  var window=ToolWindow("Preparar retratos",body);
  var singlePanel=new StackPanel{Visibility=batchMode?Visibility.Collapsed:Visibility.Visible};
  var batchPanel=new StackPanel{Visibility=batchMode?Visibility.Visible:Visibility.Collapsed};
  body.Children.Add(singlePanel);body.Children.Add(batchPanel);

  // Single photo workflow
  var photo=new TextBox{IsReadOnly=true};var uid=new TextBox();
  var singleNote=CopyText("Elegí una foto, prepará la vista previa y confirmá el ID antes de guardar (512 × 512 PNG). Todo se procesa en tu PC.");
  var singlePreview=new Image{Height=280,Stretch=Stretch.Uniform};
  var singleDetect=new CheckBox{Content="Detectar un único rostro automáticamente",IsChecked=true};
  var singleRemove=new CheckBox{Content="Quitar fondo con el modelo local",IsChecked=false};
  var x=new Slider{Minimum=0,Maximum=1,Value=.5};var y=new Slider{Minimum=0,Maximum=1,Value=.5};var zoom=new Slider{Minimum=1,Maximum=3,Value=1};
  var choose=new Button{Content="Elegir foto…"};var prepare=new Button{Content="Preparar vista previa"};var save=new Button{Content="Guardar retrato PNG…",IsEnabled=false};
  AutomationProperties.SetName(photo,"Foto original");AutomationProperties.SetName(uid,"ID confirmado en Football Manager");AutomationProperties.SetName(x,"Encuadre horizontal");AutomationProperties.SetName(y,"Encuadre vertical");AutomationProperties.SetName(zoom,"Acercamiento");AutomationProperties.SetName(singlePreview,"Vista previa del retrato");
  AutomationProperties.SetAutomationId(photo,"PortraitPhoto");AutomationProperties.SetAutomationId(uid,"PortraitUid");AutomationProperties.SetAutomationId(singlePreview,"PortraitPreview");
  singlePanel.Children.Add(singleNote);singlePanel.Children.Add(choose);singlePanel.Children.Add(photo);singlePanel.Children.Add(singleDetect);singlePanel.Children.Add(singleRemove);
  foreach(var (label,slider) in new[]{("Encuadre horizontal",x),("Encuadre vertical",y),("Acercamiento",zoom)}){singlePanel.Children.Add(CopyText(label));singlePanel.Children.Add(slider);}
  singlePanel.Children.Add(prepare);singlePanel.Children.Add(singlePreview);singlePanel.Children.Add(CopyText("ID confirmado en Football Manager (se guarda como face_ID.png)"));singlePanel.Children.Add(uid);singlePanel.Children.Add(save);

  // Batch workflow
  var batchNote=CopyText("Elegí hasta 100 fotos o una carpeta, procesá el lote localmente y confirmá cada ID antes de exportar un pack nuevo (512 × 512 PNG + config.xml). Tus archivos originales no se modifican.");
  var batchDetect=new CheckBox{Content="Detectar un único rostro automáticamente",IsChecked=true};
  var fallback=new CheckBox{Content="Encuadre centrado si no se detecta un único rostro",IsChecked=true};
  var batchRemove=new CheckBox{Content="Quitar fondo con el modelo local",IsChecked=false};
  var pickFiles=new Button{Content="Elegir fotos…",Margin=new Thickness(0,0,8,0)};
  var pickFolder=new Button{Content="Elegir carpeta…"};
  var sourceButtons=new WrapPanel{Margin=new Thickness(0,4,0,8)};sourceButtons.Children.Add(pickFiles);sourceButtons.Children.Add(pickFolder);
  var process=new Button{Content="Procesar lote",IsEnabled=false,Margin=new Thickness(0,0,8,0)};
  var cancel=new Button{Content="Cancelar operación",IsEnabled=false,Margin=new Thickness(0,0,8,0)};
  var export=new Button{Content="Exportar pack de retratos…",IsEnabled=false};
  var actionButtons=new WrapPanel{Margin=new Thickness(0,6,0,8)};actionButtons.Children.Add(process);actionButtons.Children.Add(cancel);actionButtons.Children.Add(export);
  var grid=new DataGrid{AutoGenerateColumns=false,Height=240,CanUserAddRows=false,CanUserDeleteRows=false,HeadersVisibility=DataGridHeadersVisibility.Column,GridLinesVisibility=DataGridGridLinesVisibility.None,Background=(Brush)FindResource("TableBrush"),Foreground=(Brush)FindResource("TextBrush"),BorderBrush=(Brush)FindResource("BorderBrush"),EnableRowVirtualization=true,EnableColumnVirtualization=true};
  grid.Columns.Add(new DataGridTextColumn{Header="Archivo",Binding=new System.Windows.Data.Binding("FileName"),IsReadOnly=true,Width=new DataGridLength(1.2,DataGridLengthUnitType.Star)});
  grid.Columns.Add(new DataGridTextColumn{Header="Estado",Binding=new System.Windows.Data.Binding("Status"),IsReadOnly=true,Width=new DataGridLength(1.2,DataGridLengthUnitType.Star)});
  grid.Columns.Add(new DataGridTextColumn{Header="ID confirmado",Binding=new System.Windows.Data.Binding("ResourceId"){Mode=System.Windows.Data.BindingMode.TwoWay,UpdateSourceTrigger=System.Windows.Data.UpdateSourceTrigger.PropertyChanged},Width=130});
  grid.Columns.Add(new DataGridCheckBoxColumn{Header="Incluir",Binding=new System.Windows.Data.Binding("Included"){Mode=System.Windows.Data.BindingMode.TwoWay,UpdateSourceTrigger=System.Windows.Data.UpdateSourceTrigger.PropertyChanged},Width=70});
  var batchPreview=new Image{Height=200,Stretch=Stretch.Uniform,Margin=new Thickness(0,10,0,0)};
  var previewInfo=CopyText("Seleccioná una fila procesada para revisar su vista previa.");
  AutomationProperties.SetName(grid,"Lote de retratos");AutomationProperties.SetAutomationId(grid,"BatchPortraitsGrid");
  AutomationProperties.SetName(batchPreview,"Vista previa del retrato seleccionado");AutomationProperties.SetAutomationId(batchPreview,"BatchPortraitPreview");
  batchPanel.Children.Add(batchNote);batchPanel.Children.Add(sourceButtons);batchPanel.Children.Add(batchDetect);batchPanel.Children.Add(fallback);batchPanel.Children.Add(batchRemove);batchPanel.Children.Add(actionButtons);batchPanel.Children.Add(grid);batchPanel.Children.Add(batchPreview);batchPanel.Children.Add(previewInfo);

  var singleWork=Path.Combine(Path.GetTempPath(),"FMHub","portraits",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(singleWork);
  var batchWork=Path.Combine(Path.GetTempPath(),"FMHub","portraits-batch",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(batchWork);
  string? prepared=null;Process? worker=null;CancellationTokenSource? cts=null;
  List<BatchPortraitItem> items=[];bool singleBusy=false,batchBusy=false,processed=false;

  void RefreshModeEnabled(){var anyBusy=singleBusy||batchBusy;singleTab.IsEnabled=batchTab.IsEnabled=!anyBusy;}
  void ApplyMode(){var isBatch=batchTab.IsChecked==true;singlePanel.Visibility=isBatch?Visibility.Collapsed:Visibility.Visible;batchPanel.Visibility=isBatch?Visibility.Visible:Visibility.Collapsed;}
  singleTab.Checked+=(_,_)=>ApplyMode();batchTab.Checked+=(_,_)=>ApplyMode();

  void InvalidateSingle(){prepared=null;save.IsEnabled=false;}
  void SetSingleBusy(bool value){singleBusy=value;choose.IsEnabled=prepare.IsEnabled=singleDetect.IsEnabled=singleRemove.IsEnabled=x.IsEnabled=y.IsEnabled=zoom.IsEnabled=!value;save.IsEnabled=!value&&prepared is not null;RefreshModeEnabled();}
  void RefreshExportState(){export.IsEnabled=!batchBusy&&processed&&items.Any(i=>i.Included&&!string.IsNullOrEmpty(i.PreviewPath));}
  void SetBatchBusy(bool value){batchBusy=value;pickFiles.IsEnabled=pickFolder.IsEnabled=batchDetect.IsEnabled=fallback.IsEnabled=batchRemove.IsEnabled=grid.IsEnabled=!value;process.IsEnabled=!value&&items.Count>0;cancel.IsEnabled=value;RefreshExportState();RefreshModeEnabled();}

  choose.Click+=async(_,_)=>{
   if(singleBusy||batchBusy)return;
   var picker=new OpenFileDialog{Filter="Imágenes|*.png;*.jpg;*.jpeg;*.webp"};if(picker.ShowDialog(window)!=true)return;
   InvalidateSingle();photo.Text=picker.FileName;
   if(!string.Equals(Path.GetExtension(picker.FileName),".webp",StringComparison.OrdinalIgnoreCase))return;
   SetSingleBusy(true);singleNote.Text="Convirtiendo WEBP a PNG…";
   try{var r=await RunGraphicsJobAsync(singleWork,new{action="convert",photo=picker.FileName},60,p=>worker=p);photo.Text=r.GetProperty("png").GetString();singleNote.Text=r.GetProperty("message").GetString();}
   catch(Exception ex){photo.Text="";singleNote.Text="No se pudo convertir la foto WEBP: "+ex.Message;}
   finally{SetSingleBusy(false);}
  };
  singleDetect.Click+=(_,_)=>InvalidateSingle();singleRemove.Click+=(_,_)=>InvalidateSingle();x.ValueChanged+=(_,_)=>InvalidateSingle();y.ValueChanged+=(_,_)=>InvalidateSingle();zoom.ValueChanged+=(_,_)=>InvalidateSingle();
  prepare.Click+=async(_,_)=>{if(singleBusy||batchBusy)return;InvalidateSingle();SetSingleBusy(true);singleNote.Text="Preparando retrato…";try{var r=await RunGraphicsJobAsync(singleWork,new{action="preview",photo=photo.Text,detect=singleDetect.IsChecked==true,remove_background=singleRemove.IsChecked==true,x=x.Value,y=y.Value,zoom=zoom.Value},90,p=>worker=p);prepared=r.GetProperty("preview").GetString();singlePreview.Source=ToolImage(prepared!);singleNote.Text=r.GetProperty("message").GetString();}catch(Exception ex){singleNote.Text=ex.Message;}finally{SetSingleBusy(false);}};
  save.Click+=async(_,_)=>{
   var trimmedId=uid.Text.Trim();
   if(prepared is null||trimmedId.Length>12||!MappingEngine.IsValidId(trimmedId)){singleNote.Text="Confirmá un ID numérico positivo antes de guardar.";return;}
   var picker=new SaveFileDialog{Title="Guardar retrato PNG",Filter="Imagen PNG|*.png",DefaultExt=".png",FileName=PackMerge.PortraitFileName(trimmedId),OverwritePrompt=true};
   if(picker.ShowDialog(window)!=true)return;
   SetSingleBusy(true);
   try{await Task.Run(()=>PackMerge.ExportSinglePortrait(prepared,picker.FileName));singleNote.Text="Retrato guardado en "+picker.FileName;}
   catch(Exception ex){singleNote.Text=ex.Message;}
   finally{SetSingleBusy(false);}
  };

  void LoadPaths(IEnumerable<string> paths){
   var exts=new HashSet<string>(StringComparer.OrdinalIgnoreCase){".png",".jpg",".jpeg",".webp"};
   items=paths.Where(p=>File.Exists(p)&&exts.Contains(Path.GetExtension(p))).Distinct(StringComparer.OrdinalIgnoreCase).Take(100).Select(p=>new BatchPortraitItem{SourcePath=p}).ToList();
   processed=false;batchPreview.Source=null;grid.ItemsSource=items;
   batchNote.Text=items.Count>0?$"Se cargaron {items.Count} fotos (máximo 100). Pulsá Procesar lote.":"No se encontraron imágenes PNG/JPG/WEBP.";
   previewInfo.Text="Seleccioná una fila procesada para revisar su vista previa.";
   SetBatchBusy(false);
  }
  _batchLoader=LoadPaths;
  pickFiles.Click+=(_,_)=>{var picker=new OpenFileDialog{Filter="Imágenes|*.png;*.jpg;*.jpeg;*.webp",Multiselect=true};if(picker.ShowDialog(window)==true)LoadPaths(picker.FileNames);};
  pickFolder.Click+=(_,_)=>{var picker=new OpenFolderDialog{Title="Elegí una carpeta con retratos"};if(picker.ShowDialog(window)==true)LoadPaths(Directory.EnumerateFiles(picker.FolderName).OrderBy(f=>f,StringComparer.OrdinalIgnoreCase));};
  grid.SelectionChanged+=async(_,_)=>{if(grid.SelectedItem is BatchPortraitItem item){if(!string.IsNullOrEmpty(item.PreviewPath)&&File.Exists(item.PreviewPath)){var p=item.PreviewPath;previewInfo.Text=$"{item.FileName} · {item.Status}";var bmp=await Task.Run(()=>{try{return ToolImage(p);}catch{return null;}});if(ReferenceEquals(grid.SelectedItem,item))batchPreview.Source=bmp;}else{batchPreview.Source=null;previewInfo.Text=string.IsNullOrEmpty(item.Error)?item.Status:item.Error;}}};
  process.Click+=async(_,_)=>{
   if(singleBusy||batchBusy||items.Count==0)return;
   cts=new();SetBatchBusy(true);processed=false;batchPreview.Source=null;batchNote.Text=$"Procesando {items.Count} fotos…";
   try {
    var r=await RunGraphicsJobAsync(batchWork,new{action="batch",photos=items.Select(i=>i.SourcePath).ToArray(),detect=batchDetect.IsChecked==true,fallback_manual=fallback.IsChecked==true,remove_background=batchRemove.IsChecked==true},300,p=>worker=p,cts.Token);
    var parsed=r.GetProperty("items").EnumerateArray().ToList();
    for(int i=0;i<Math.Min(items.Count,parsed.Count);i++){
     var el=parsed[i];var item=items[i];
     item.PreviewPath=el.GetProperty("preview").GetString()??"";
     item.Error=el.GetProperty("error").GetString()??"";
     if(string.IsNullOrEmpty(item.ResourceId))item.ResourceId=el.GetProperty("suggested_id").GetString()??"";
     if(!string.IsNullOrEmpty(item.Error)){item.Status="Error: "+item.Error;item.Included=false;}
     else{var okDet=el.GetProperty("detected").GetBoolean();var fb=el.GetProperty("fallback").GetBoolean();item.Status=okDet?"Rostro detectado":(fb?"Encuadre centrado":"Encuadre manual");item.Included=true;}
    }
    processed=true;grid.Items.Refresh();batchNote.Text=r.GetProperty("message").GetString();
   }catch(Exception ex){batchNote.Text=ex.Message;}finally{cts?.Dispose();cts=null;SetBatchBusy(false);}
  };
  cancel.Click+=(_,_)=>{cts?.Cancel();if(worker is not null&&!worker.HasExited)try{worker.Kill(true);}catch{}};
  export.Click+=async(_,_)=>{
   if(singleBusy||batchBusy)return;
   grid.CommitEdit(DataGridEditingUnit.Cell,true);grid.CommitEdit(DataGridEditingUnit.Row,true);
   var selected=items.Where(i=>i.Included&&!string.IsNullOrEmpty(i.PreviewPath)).ToList();
   if(selected.Count==0){batchNote.Text="Incluí al menos un retrato procesado.";return;}
   var invalid=selected.FirstOrDefault(i=>i.ResourceId.Length>12||!MappingEngine.IsValidId(i.ResourceId));
   if(invalid is not null){batchNote.Text=$"Confirmá un ID numérico positivo válido para {invalid.FileName}.";return;}
   if(selected.Select(i=>i.ResourceId).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=selected.Count){batchNote.Text="Hay IDs repetidos en el lote. Cada retrato incluido necesita un ID único.";return;}
   var picker=new OpenFolderDialog{Title="Elegí la carpeta que contendrá el nuevo pack de retratos"};if(picker.ShowDialog(window)!=true)return;
   SetBatchBusy(true);
   try {
    var output=Path.Combine(picker.FolderName,"FMHub-retratos-"+Guid.NewGuid().ToString("N")[..8]);
    var rows=selected.Select(i=>new GraphicRow{FullPath=i.PreviewPath,RelativePath=PackMerge.PortraitFileName(i.ResourceId),ResourceId=i.ResourceId,Preset=Presets.ByKey("face")}).ToList();
    await Task.Run(()=>PackMerge.Export(new(rows,[],0,[]),output,fileName:r=>PackMerge.PortraitFileName(r.ResourceId)));
    batchNote.Text=$"Pack con {rows.Count} retratos y config.xml guardado en "+output;
   }catch(Exception ex){batchNote.Text=ex.Message;}finally{SetBatchBusy(false);}
  };
  window.Closing+=(_,_)=>{_batchLoader=null;cts?.Cancel();if(worker is not null&&!worker.HasExited)try{worker.Kill(true);}catch{}};
  window.Show();
 }

 private static string FindSourceRoot(){var dir=new DirectoryInfo(AppContext.BaseDirectory);while(dir is not null){if(File.Exists(Path.Combine(dir.FullName,"app_desktop.py")))return dir.FullName;dir=dir.Parent;}throw new IOException("No se encontró el procesador de imágenes. Usá el instalador completo de FMHub.");}
 private void MergePacks_Click(object sender,RoutedEventArgs e) {
  var body=new StackPanel{Margin=new Thickness(20)};var first=new TextBox{IsReadOnly=true};var second=new TextBox{IsReadOnly=true};var note=CopyText("Compará dos packs y elegí qué imagen conservar en cada coincidencia. Se exporta una carpeta nueva; tus packs y el trabajo abierto se conservan.");var presetPicker=new ComboBox{ItemsSource=Presets.All,SelectedItem=_currentPreset};var scan=new Button{Content="Comparar packs"};var export=new Button{Content="Exportar pack combinado…",IsEnabled=false};var grid=new DataGrid{AutoGenerateColumns=false,Height=220,CanUserAddRows=false,CanUserDeleteRows=false,HeadersVisibility=DataGridHeadersVisibility.Column,GridLinesVisibility=DataGridGridLinesVisibility.None,Background=(Brush)FindResource("TableBrush"),Foreground=(Brush)FindResource("TextBrush"),BorderBrush=(Brush)FindResource("BorderBrush"),EnableRowVirtualization=true,EnableColumnVirtualization=true};
  grid.Columns.Add(new DataGridTextColumn{Header="Destino",Binding=new System.Windows.Data.Binding("Target"),IsReadOnly=true,Width=new DataGridLength(1,DataGridLengthUnitType.Star)});grid.Columns.Add(new DataGridCheckBoxColumn{Header="Usar pack B",Binding=new System.Windows.Data.Binding("UseSecond"){Mode=System.Windows.Data.BindingMode.TwoWay,UpdateSourceTrigger=System.Windows.Data.UpdateSourceTrigger.PropertyChanged}});
  var aImage=new Image{Height=180,Width=230,Stretch=Stretch.Uniform};var bImage=new Image{Height=180,Width=230,Stretch=Stretch.Uniform};var images=new WrapPanel();images.Children.Add(aImage);images.Children.Add(bImage);var files=CopyText("Seleccioná un conflicto para comparar A (izquierda) y B (derecha).");var progress=CopyText("");var cancel=new Button{Content="Cancelar operación",IsEnabled=false};CancellationTokenSource? operation=null;MergePlan? plan=null;
  AutomationProperties.SetName(first,"Ruta del pack A");AutomationProperties.SetName(second,"Ruta del pack B");AutomationProperties.SetName(presetPicker,"Regla para imágenes sin asociación XML");AutomationProperties.SetName(grid,"Conflictos entre packs");AutomationProperties.SetName(aImage,"Imagen del pack A");AutomationProperties.SetName(bImage,"Imagen del pack B");
  var title=CopyText("Combinar packs");title.FontSize=(double)FindResource("FontHeading");title.FontWeight=FontWeights.SemiBold;body.Children.Add(title);body.Children.Add(note);var window=ToolWindow("Combinar packs",body);var pickers=new List<Button>();
  void ResetPlan(){plan=null;export.IsEnabled=false;grid.ItemsSource=null;aImage.Source=null;bImage.Source=null;progress.Text="Compará los packs para revisar sus coincidencias.";}
  void Working(bool value){foreach(var button in pickers)button.IsEnabled=!value;presetPicker.IsEnabled=grid.IsEnabled=scan.IsEnabled=!value;cancel.IsEnabled=value;export.IsEnabled=!value&&plan is not null;}
  presetPicker.SelectionChanged+=(_,_)=>ResetPlan();
  foreach(var (label,box) in new[]{("Elegir pack A…",first),("Elegir pack B…",second)}){var pick=new Button{Content=label};pick.Click+=(_,_)=>{var dialog=new OpenFolderDialog();if(dialog.ShowDialog(window)==true){box.Text=dialog.FolderName;ResetPlan();}};pickers.Add(pick);body.Children.Add(pick);body.Children.Add(box);}
  body.Children.Add(CopyText("Regla para imágenes sin asociación XML"));body.Children.Add(presetPicker);body.Children.Add(scan);body.Children.Add(progress);body.Children.Add(grid);body.Children.Add(images);body.Children.Add(files);body.Children.Add(export);body.Children.Add(cancel);
  grid.SelectionChanged+=async(_,_)=>{if(grid.SelectedItem is MergeChoice c){var fa=c.FirstFile;var fb=c.SecondFile;files.Text="A: "+fa+"\nB: "+fb;try{var (imgA,imgB)=await Task.Run(()=>(ToolImage(fa),ToolImage(fb)));if(ReferenceEquals(grid.SelectedItem,c)){aImage.Source=imgA;bImage.Source=imgB;}}catch(Exception ex){if(ReferenceEquals(grid.SelectedItem,c))files.Text=ex.Message;}}};
  scan.Click+=async(_,_)=>{if(operation is not null)return;operation=new();ResetPlan();Working(true);try{var a=first.Text;var b=second.Text;var preset=(Preset)presetPicker.SelectedItem;plan=await Task.Run(()=>PackMerge.Plan(a,b,preset,operation.Token));grid.ItemsSource=plan.Conflicts;progress.Text=$"{plan.Unique.Count} asociaciones únicas · {plan.Conflicts.Count} coincidencias · {plan.Skipped} imágenes sin ID omitidas."+(plan.Warnings.Count>0?" Avisos: "+string.Join("; ",plan.Warnings.Take(5)):"");export.IsEnabled=true;}catch(Exception ex){progress.Text=ex.Message;}finally{operation=null;Working(false);}};
  export.Click+=async(_,_)=>{if(plan is null||operation is not null)return;grid.CommitEdit(DataGridEditingUnit.Cell,true);grid.CommitEdit(DataGridEditingUnit.Row,true);var dialog=new OpenFolderDialog{Title="Carpeta que contendrá el pack combinado"};if(dialog.ShowDialog(window)!=true)return;var output=Path.Combine(dialog.FolderName,"FMHub-combinado-"+Guid.NewGuid().ToString("N")[..8]);operation=new();Working(true);try{await Task.Run(()=>PackMerge.Export(plan,output,operation.Token));progress.Text="Pack combinado guardado en "+output;}catch(Exception ex){progress.Text=ex.Message;}finally{operation=null;Working(false);}};
  cancel.Click+=(_,_)=>operation?.Cancel();window.Closing+=(_,args)=>{if(operation is not null){operation.Cancel();args.Cancel=true;progress.Text="Cancelando. Volvé a cerrar cuando termine la operación.";}};window.Show();
 }
}
