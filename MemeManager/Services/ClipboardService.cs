using System.Runtime.InteropServices;
using MemeManager.Infrastructure;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace MemeManager.Services;

// 剪贴板服务（Phase 3.3，原 PasteService 改名 + 实例化）：
// 涵盖"复制图片到剪贴板"与"发到外部窗口（塞剪贴板 + 模拟 Ctrl+V）"两类行为。
// 两者本质都是"把数据交给系统/外部目标"，故归并到 ClipboardService。
//
// 注：OutputMemeToCursorAsync 的"cursor"指键盘输入焦点（Ctrl+V 落点），不是鼠标位置——
// 它把图写入剪贴板后把焦点切到目标窗口并模拟 Ctrl+V，本质仍是剪贴板输出行为。
public class ClipboardService
{
    /// <summary>
    /// 将指定路径的图片复制到系统剪贴板（仅写入，不模拟粘贴）。
    /// 同时写入 Bitmap 与 StorageItem，使目标程序既可粘贴为图片也可粘贴为文件。
    /// </summary>
    public async Task CopyImageToClipboardAsync(string filePath)
    {
        if (!File.Exists(filePath)) return;

        try
        {
            // 延迟提供（SetDataProvider）：不在调用瞬间同步构造 StorageFile / Bitmap 等跨公寓
            // COM 对象，而是等目标进程真正读取剪贴板时才提供，避开 CDataPackage::GetDataHere
            // 跨公寓释放导致的 0x40080201 崩溃（dump 证实崩溃发生在其他进程读取剪贴板时）。
            // 闭包仅捕获 string 路径（值类型）。provider 回调刻意做成【同步】(见下方 lambda 无 async)：
            // 若用 await 会 Post 回 UI 线程公寓，与发送瞬间 UI 操作抢线程 → 卡顿+偶发失败；
            // 同步在系统回调线程取数可避免跨线程排队，同时保留延迟提供的不崩特性。
            var path = Path.GetFullPath(filePath);
            var package = new DataPackage();

            package.SetDataProvider(StandardDataFormats.StorageItems, (request) =>
            {
                var deferral = request.GetDeferral();
                try
                {
                    var file = StorageFile.GetFileFromPathAsync(path).GetAwaiter().GetResult();
                    request.SetData((System.Collections.Generic.IReadOnlyList<Windows.Storage.IStorageItem>)[file]);
                }
                catch (Exception ex)
                {
                    Logger.Log("复制到剪贴板(StorageItems 提供)失败: " + ex.Message);
                }
                finally
                {
                    deferral.Complete();
                }
            });

            // Bitmap 兜底：给只认 Bitmap 的老客户端（GIF 会静态化，已知代价）
            package.SetDataProvider(StandardDataFormats.Bitmap, (request) =>
            {
                var deferral = request.GetDeferral();
                try
                {
                    var bytes = File.ReadAllBytes(path);
                    var ms = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                    using (var dw = ms.GetOutputStreamAt(0))
                    using (var dwStream = dw.AsStreamForWrite())
                    {
                        dwStream.Write(bytes, 0, bytes.Length);
                        dwStream.Flush();
                    }
                    ms.Seek(0);
                    request.SetData(
                        Windows.Storage.Streams.RandomAccessStreamReference.CreateFromStream(ms));
                }
                catch (Exception ex)
                {
                    Logger.Log("复制到剪贴板(Bitmap 提供)失败: " + ex.Message);
                }
                finally
                {
                    deferral.Complete();
                }
            });

            Clipboard.SetContent(package);
            // Flush 在剪贴板被其他进程占用时可能抛 COMException，这里忽略，
            // SetContent 已足够让随后的 Ctrl+V 使用数据
            try
            {
                Clipboard.Flush();
            }
            catch
            {
            }
        }
        catch (Exception ex)
        {
            Logger.Log("================ 复制到剪贴板失败 ================");
            Logger.Log($"异常类型: {ex.GetType().FullName}");
            Logger.Log($"错误原因: {ex.Message}");
            Logger.Log($"堆栈轨迹:\n{ex.StackTrace}");
            if (ex.InnerException != null)
            {
                Logger.Log($"内部异常: {ex.InnerException.Message}");
            }
            Logger.Log("=================================================");
        }
    }

    /// <summary>
    /// 异步将指定路径的表情包输出到当前光标所在的文本框
    /// </summary>
    /// <param name="targetWindow">可选：指定接收 Ctrl+V 的目标窗口；为空则发送到当前前台窗口</param>
    public async Task OutputMemeToCursorAsync(string filePath, IntPtr? targetWindow = null)
    {
        if (!File.Exists(filePath)) return;

        try
        {

            await CopyImageToClipboardAsync(filePath);

            // 数据改为延迟提供（SetDataProvider 异步构造），粘贴前多等一会确保
            // 目标进程读取时数据已就绪，避免 Ctrl+V 早于数据提供完成
            await Task.Delay(10);

            // 若未显式指定目标，则取当前前台窗口（通常是用户正在输入的应用）
            IntPtr target = targetWindow.HasValue && targetWindow.Value != IntPtr.Zero
                ? targetWindow.Value
                : NativeMethods.GetForegroundWindow();

            TriggerCtrlV(target);
        }
        catch (Exception ex)
        {
            Logger.Log("================ 表情包粘贴失败 ================");
            Logger.Log($"异常类型: {ex.GetType().FullName}");
            Logger.Log($"错误原因: {ex.Message}");
            Logger.Log($"堆栈轨迹:\n{ex.StackTrace}");
            if (ex.InnerException != null)
            {
                Logger.Log($"内部异常: {ex.InnerException.Message}");
            }
            Logger.Log("================================================");
        }
    }

    /// <summary>
    /// 仅用 Win32 读取剪贴板中的文件路径（CF_HDROP）。第三方应用（如 QQ）的数据对象可能拒绝
    /// WinRT 请求的 FORMATETC（GetStorageItemsAsync 抛 DV_E_FORMATETC），此时 CF_HDROP 通常仍可用。
    /// </summary>
    public List<string> GetClipboardFilePathsByWin32()
    {
        var paths = new List<string>();
        if (!OpenClipboardWithRetry())
        {
            Logger.Log($"[Paste] Win32: OpenClipboard 失败, lastError={Marshal.GetLastWin32Error()}");
            return paths;
        }

        try
        {
            var formats = new List<string>();
            uint format = 0;
            while ((format = NativeMethods.EnumClipboardFormats(format)) != 0)
                formats.Add(DescribeClipboardFormat(format));
            Logger.Log($"[Paste] Win32: 原始格式=[{string.Join(",", formats)}]");

            IntPtr hDrop = NativeMethods.GetClipboardData(NativeMethods.CF_HDROP);
            if (hDrop == IntPtr.Zero)
            {
                Logger.Log($"[Paste] Win32: 无 CF_HDROP, lastError={Marshal.GetLastWin32Error()}");
                return paths;
            }

            uint count = NativeMethods.DragQueryFile(hDrop, uint.MaxValue, IntPtr.Zero, 0);
            Logger.Log($"[Paste] Win32: CF_HDROP 文件数={count}");
            for (uint i = 0; i < count; i++)
            {
                uint length = NativeMethods.DragQueryFile(hDrop, i, IntPtr.Zero, 0);
                if (length == 0) continue;

                IntPtr buffer = Marshal.AllocHGlobal((int)(length + 1) * sizeof(char));
                try
                {
                    uint copied = NativeMethods.DragQueryFile(hDrop, i, buffer, length + 1);
                    if (copied > 0)
                        paths.Add(Marshal.PtrToStringUni(buffer, (int)copied) ?? "");
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
        return paths;
    }

    private static bool OpenClipboardWithRetry()
    {
        for (int i = 0; i < 5; i++)
        {
            if (NativeMethods.OpenClipboard(IntPtr.Zero)) return true;
            Thread.Sleep(20);
        }
        return false;
    }

    private static string DescribeClipboardFormat(uint format)
    {
        const int BufferChars = 256;
        IntPtr buffer = Marshal.AllocHGlobal(BufferChars * sizeof(char));
        try
        {
            int length = NativeMethods.GetClipboardFormatName(format, buffer, BufferChars);
            return length > 0 ? $"{format}:{Marshal.PtrToStringUni(buffer, length)}" : format.ToString();
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static void TriggerCtrlV(IntPtr? targetWindow = null)
    {
        // 若指定了目标窗口，先把前台焦点切过去，确保 Ctrl+V 落在正确的应用里
        if (targetWindow.HasValue && targetWindow.Value != IntPtr.Zero)
        {
            NativeMethods.SetForegroundWindow(targetWindow.Value);
            System.Threading.Thread.Sleep(20);
        }

        var inputs = new NativeMethods.INPUT[4];

        inputs[0].type = NativeMethods.INPUT_KEYBOARD;
        inputs[0].U.ki = new NativeMethods.KEYBDINPUT { wVk = NativeMethods.VK_CONTROL, dwFlags = 0 };

        inputs[1].type = NativeMethods.INPUT_KEYBOARD;
        inputs[1].U.ki = new NativeMethods.KEYBDINPUT { wVk = NativeMethods.VK_V, dwFlags = 0 };

        inputs[2].type = NativeMethods.INPUT_KEYBOARD;
        inputs[2].U.ki = new NativeMethods.KEYBDINPUT { wVk = NativeMethods.VK_V, dwFlags = NativeMethods.KEYEVENTF_KEYUP };

        inputs[3].type = NativeMethods.INPUT_KEYBOARD;
        inputs[3].U.ki = new NativeMethods.KEYBDINPUT { wVk = NativeMethods.VK_CONTROL, dwFlags = NativeMethods.KEYEVENTF_KEYUP };

        int size = Marshal.SizeOf<NativeMethods.INPUT>();

        uint sent = NativeMethods.SendInput((uint)inputs.Length, inputs, size);

        Logger.Log($"[SendInput 调试] 预期发送: {inputs.Length}，实际成功接收: {sent}，结构体大小: {size} 字节");

        if (sent < inputs.Length)
        {
            int errorCode = Marshal.GetLastWin32Error();
            Logger.Log($"[SendInput 警告] 模拟失败！Win32 错误码: {errorCode}");
        }
    }
}
