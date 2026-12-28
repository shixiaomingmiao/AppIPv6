using System;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

[assembly:AssemblyTitle("IPv6 工具安装程序")]
[assembly:AssemblyVersion("2.0.0.0")]
class Setup {
    static void Install(string dir){
        if(dir.StartsWith(@"\\")||dir==Path.GetPathRoot(dir))throw new IOException("请选择本地专用目录。");
        Directory.CreateDirectory(dir);
        if(Directory.GetFileSystemEntries(dir).Length!=0)throw new IOException("请选择空目录，以免覆盖现有文件。");
        foreach(string file in new[]{"IPv6Tool.exe","net.ico"}){
            using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream(file))
            using(var output=new FileStream(Path.Combine(dir,file),FileMode.CreateNew,FileAccess.Write))
                input.CopyTo(output);
        }
    }
    [STAThread] static int Main(string[] args){
        Application.EnableVisualStyles();
        if(args.Length==1&&args[0]=="--test"){
            Install(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"test-"+Guid.NewGuid().ToString("N")));
            return 0;
        }
        string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","IPv6Tool");
        while(true){
            var answer=MessageBox.Show("安装到以下目录？\n\n"+dir+"\n\n选择“否”可自选空文件夹。","IPv6 工具 2.0.0 安装",MessageBoxButtons.YesNoCancel);
            if(answer==DialogResult.Cancel)return 0;
            if(answer==DialogResult.No){
                using(var dlg=new FolderBrowserDialog{Description="选择 IPv6 工具的安装目录（空文件夹）"}){
                    if(dlg.ShowDialog()!=DialogResult.OK)return 0;
                    dir=dlg.SelectedPath;
                }
            }
            try{Install(dir);break;}
            catch(Exception ex){MessageBox.Show(ex.Message,"安装失败");}
        }
        string link=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"IPv6 工具.lnk");
        if(!File.Exists(link)&&MessageBox.Show("创建桌面快捷方式？","IPv6 工具",MessageBoxButtons.YesNo)==DialogResult.Yes){
            try{
                dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                dynamic item=shell.CreateShortcut(link);
                item.TargetPath=Path.Combine(dir,"IPv6Tool.exe");item.WorkingDirectory=dir;item.Save();
            }catch(Exception ex){MessageBox.Show(ex.Message,"快捷方式创建失败");}
        }
        MessageBox.Show("安装完成，请运行\n"+Path.Combine(dir,"IPv6Tool.exe"),"IPv6 工具");
        return 0;
    }
}
