# NormalMapDraw SAF 运行时桥（Android Storage Access Framework）

纯 C# 的 SAF 桥接层，位于 `Assets/NormalMapDraw/Runtime/Platform/Android/Storage/`，随
`NormalMapDraw.Platform.Android` 程序集编译。不改动任何 asmdef / Core / App / 测试代码，
不引入第三方 Java/AAR，不申请任何网络权限（本层不产生权限声明；项目清单本身也不含网络权限）。

## 能力

- `RequestDirectoryAsync` / `RequestFileAsync`：通过 `ACTION_OPEN_DOCUMENT_TREE` /
  `ACTION_OPEN_DOCUMENT` 选择目录或文件，成功结果会自动尝试持久化读写 URI 权限。
- `ListChildrenAsync` / `FindChildAsync` / `ResolveRelativeAsync`：列目录、单段查找、
  按相对路径逐段解析文档（相当于 `DocumentFile` 语义，但完全基于
  `DocumentsContract` + `ContentResolver`，不依赖 AndroidX）。
- `OpenReadAsync` / `CreateWriteAsync` / `CreateDirectoryAsync`：读流、新建写流、建目录。
- `TakePersistablePermissionAsync` / `ReleasePersistablePermissionAsync` /
  `GetPersistedPermissionsAsync` / `HasPersistedPermission`：持久化权限管理。
- `SafReadStream` / `SafWriteStream`：把 `ContentResolver` 的
  `InputStream` / `OutputStream` 包装为 .NET `Stream`；读写使用原始 `AndroidJNI`
  并显式拷回字节，保证 Java 侧写入的数据能回到托管数组。

所有入口在非 Android 平台（含 Unity Editor）直接抛
`PlatformNotSupportedException`。相对路径拒绝 `..`、`.`、绝对路径、盘符/URI scheme 和
控制字符；Unicode（含日文）原样保留。

## 使用示例

```csharp
var pick = await SafStorageBridge.RequestDirectoryAsync();
if (pick.IsSuccess)
{
    var textures = await SafStorageBridge.ResolveRelativeAsync(pick.Uri, "tex/face.png");
    using (var stream = SafStorageBridge.OpenRead(textures.Value.Uri))
    {
        // stream 是 SafReadStream；大批量拷贝可用 SafStreamCopy.CopyAsync(..., ct)。
    }
}
```

## 原生回调契约（最小 Java 组件）

纯 C# 可以启动 SAF Intent，也可以完成列目录/解析/流/权限等全部操作，但
`onActivityResult` 只会送达 Android `Activity`，不会送达 C#。因此选择器结果需要
一个约 60 行的小 Java Activity。桥会用 `Class.forName` 找到它并传入内嵌的 SAF Intent
（extra：`nmd.saf.intent`）与 `nmd.saf.requestCode`；若该 Activity 不存在，选择请求
立即抛 `SafNativeBridgeMissingException`（附带集成指引），其余 API 不受影响。

### `com.normalmapdraw.platform.SafResultActivity`

```java
package com.normalmapdraw.platform;

import android.app.Activity;
import android.content.Intent;
import android.database.Cursor;
import android.net.Uri;
import android.os.Bundle;
import android.provider.DocumentsContract;
import com.unity3d.player.UnityPlayer;
import java.util.concurrent.ConcurrentLinkedQueue;

public class SafResultActivity extends Activity {
    private static final ConcurrentLinkedQueue<String> RESULTS = new ConcurrentLinkedQueue<>();

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        Intent embedded = getIntent().getParcelableExtra("nmd.saf.intent");
        int requestCode = getIntent().getIntExtra("nmd.saf.requestCode", 0);
        startActivityForResult(embedded, requestCode);
    }

    @Override protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        String json;
        if (resultCode == RESULT_OK && data != null && data.getData() != null) {
            Uri uri = data.getData();
            try {
                getContentResolver().takePersistableUriPermission(uri,
                    Intent.FLAG_GRANT_READ_URI_PERMISSION | Intent.FLAG_GRANT_WRITE_URI_PERMISSION);
            } catch (Exception ignored) { }
            Uri queryable = DocumentsContract.isTreeUri(uri)
                ? DocumentsContract.buildDocumentUriUsingTree(uri, DocumentsContract.getTreeDocumentId(uri))
                : uri;
            json = "{\"requestCode\":" + requestCode + ",\"resultCode\":" + resultCode
                + ",\"uri\":\"" + jsonEscape(uri.toString())
                + "\",\"mimeType\":\"" + jsonEscape(queryColumn(queryable, DocumentsContract.Document.COLUMN_MIME_TYPE))
                + "\",\"displayName\":\"" + jsonEscape(queryColumn(queryable, DocumentsContract.Document.COLUMN_DISPLAY_NAME))
                + "\"}";
        } else {
            json = "{\"requestCode\":" + requestCode + ",\"resultCode\":" + resultCode
                + ",\"uri\":\"\",\"mimeType\":\"\",\"displayName\":\"\"}";
        }
        RESULTS.offer(json);
        UnityPlayer.UnitySendMessage("NormalMapDrawSafPump", "OnSafNativeResult", json);
        finish();
    }

    private static String queryColumn(Uri uri, String column) {
        try (Cursor c = getContentResolver().query(uri, new String[]{column}, null, null, null)) {
            return c != null && c.moveToFirst() ? c.getString(0) : "";
        } catch (Exception ignored) { return ""; }
    }

    private static String jsonEscape(String s) {
        if (s == null) return "";
        StringBuilder b = new StringBuilder(s.length() + 16);
        for (int i = 0; i < s.length(); i++) {
            char c = s.charAt(i);
            switch (c) {
                case '"': b.append("\\\""); break;
                case '\\': b.append("\\\\"); break;
                case '\n': b.append("\\n"); break;
                case '\r': b.append("\\r"); break;
                case '\t': b.append("\\t"); break;
                default:
                    if (c < 0x20) b.append(String.format("\\u%04x", (int) c));
                    else b.append(c);
            }
        }
        return b.toString();
    }

    public static String pollResult() { return RESULTS.poll(); }
    public static void clearResults() { RESULTS.clear(); }
}
```

### AndroidManifest 声明（合并进最终 manifest）

```xml
<activity
    android:name="com.normalmapdraw.platform.SafResultActivity"
    android:theme="@android:style/Theme.Translucent.NoTitleBar"
    android:exported="false"
    android:excludeFromRecents="true" />
```

结果投递有两条路径：Activity 直接 `UnitySendMessage` 给隐藏的
`NormalMapDrawSafPump` 物体（方法 `OnSafNativeResult`），同时写入静态队列，
由同一隐藏 MonoBehaviour 每帧 `pollResult()` 轮询。二者互为冗余。

## 线程与生命周期

- 选择结果通过结果泵在主线程送达；等待侧 continuation 可能在线程池上继续，
  触碰 Unity API 前请自行回到主线程。
- 所有 `Async` 文件/目录/权限操作在 `Task.Run` 上执行（Java 调用本身由 Unity
  负责线程挂接）；流对象创建后可在任意单线程使用。
- 每个选择请求支持 `CancellationToken` 与可配置 `PickTimeout`（默认 30 分钟）；
  Java 选择器无法被中途强制取消，取消只影响 C# 侧的等待。
- 应用后台/重建期间结果可能丢失；可用 `TryTakePendingResult` 取回已入队的迟到结果，
  或用 `EnsureResultPump()` 在重启后重建泵。
- `Shutdown()` 取消全部待定请求并销毁泵。

## 已知限制

- 纯 C# 无法可靠接收 `onActivityResult`：没有上述 Java Activity 时，选择类 API
  抛 `SafNativeBridgeMissingException`；列目录、解析、流与权限 API 不受影响。
- `CreateWriteAsync(overwriteExisting: true)` 是先删除再创建，两步非原子；
  中途失败可能留下“不存在”的中间状态。
- SAF 流不可 Seek；读取不支持在 Java 调用中途取消（分块之间检查令牌）。
- `SafReadStream.Read` 每次调用分配一块 `sbyte[]` 临时缓冲（默认由调用方提供
  buffer，内部每块再拷贝一次），大数据量时可用 64 KB 以上块降低开销。
- 逐段解析区分大小写（与 Android 文档名语义一致），不自动做忽略大小写回退。
- 未在真机/Unity 编译环境验证；`verify-source.ps1` 与结构检查已通过，完整编译需
  Unity 6000.3.9f1 EditMode/Android 构建。

## 检查命令

```powershell
.\tools\verify-source.ps1
git status --short
```
