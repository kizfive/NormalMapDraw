package com.normalmapdraw.platform;

import android.app.Activity;
import android.content.Intent;
import android.database.Cursor;
import android.net.Uri;
import android.os.Bundle;
import android.provider.DocumentsContract;
import com.unity3d.player.UnityPlayer;
import java.util.concurrent.ConcurrentLinkedQueue;

public final class SafResultActivity extends Activity {
    private static final String INTENT_EXTRA = "nmd.saf.intent";
    private static final String REQUEST_EXTRA = "nmd.saf.requestCode";
    private static final ConcurrentLinkedQueue<String> RESULTS = new ConcurrentLinkedQueue<>();
    private static final String STATE_REQUEST_CODE = "nmd.saf.state.requestCode";
    private int requestCode;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        requestCode = state != null
            ? state.getInt(STATE_REQUEST_CODE, 0)
            : getIntent().getIntExtra(REQUEST_EXTRA, 0);
        if (state != null) return;
        Intent embedded = getIntent().getParcelableExtra(INTENT_EXTRA);
        if (embedded == null || requestCode <= 0) {
            deliver(RESULT_CANCELED, null);
            return;
        }
        startActivityForResult(embedded, requestCode);
    }

    @Override protected void onSaveInstanceState(Bundle state) {
        state.putInt(STATE_REQUEST_CODE, requestCode);
        super.onSaveInstanceState(state);
    }

    @Override protected void onActivityResult(int resultRequestCode, int resultCode, Intent data) {
        super.onActivityResult(resultRequestCode, resultCode, data);
        deliver(resultCode, data);
    }

    private void deliver(int resultCode, Intent data) {
        Uri uri = resultCode == RESULT_OK && data != null ? data.getData() : null;
        String mimeType = "";
        String displayName = "";
        if (uri != null) {
            int granted = data.getFlags()
                & (Intent.FLAG_GRANT_READ_URI_PERMISSION | Intent.FLAG_GRANT_WRITE_URI_PERMISSION);
            try {
                if (granted != 0) getContentResolver().takePersistableUriPermission(uri, granted);
            } catch (RuntimeException ignored) { }
            Uri queryable = DocumentsContract.isTreeUri(uri)
                ? DocumentsContract.buildDocumentUriUsingTree(uri, DocumentsContract.getTreeDocumentId(uri))
                : uri;
            mimeType = queryColumn(queryable, DocumentsContract.Document.COLUMN_MIME_TYPE);
            displayName = queryColumn(queryable, DocumentsContract.Document.COLUMN_DISPLAY_NAME);
        }

        String json = "{\"requestCode\":" + requestCode
            + ",\"resultCode\":" + resultCode
            + ",\"uri\":\"" + jsonEscape(uri == null ? "" : uri.toString())
            + "\",\"mimeType\":\"" + jsonEscape(mimeType)
            + "\",\"displayName\":\"" + jsonEscape(displayName) + "\"}";
        RESULTS.offer(json);
        UnityPlayer.UnitySendMessage("NormalMapDrawSafPump", "OnSafNativeResult", json);
        finish();
    }

    private String queryColumn(Uri uri, String column) {
        try (Cursor cursor = getContentResolver().query(uri, new String[] { column }, null, null, null)) {
            return cursor != null && cursor.moveToFirst() && !cursor.isNull(0) ? cursor.getString(0) : "";
        } catch (RuntimeException ignored) {
            return "";
        }
    }

    private static String jsonEscape(String value) {
        if (value == null) return "";
        StringBuilder escaped = new StringBuilder(value.length() + 16);
        for (int index = 0; index < value.length(); index++) {
            char character = value.charAt(index);
            switch (character) {
                case '"': escaped.append("\\\""); break;
                case '\\': escaped.append("\\\\"); break;
                case '\n': escaped.append("\\n"); break;
                case '\r': escaped.append("\\r"); break;
                case '\t': escaped.append("\\t"); break;
                default:
                    if (character < 0x20) escaped.append(String.format("\\u%04x", (int) character));
                    else escaped.append(character);
            }
        }
        return escaped.toString();
    }

    public static String pollResult() { return RESULTS.poll(); }
    public static void clearResults() { RESULTS.clear(); }
}
