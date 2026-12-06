//! Serves the external Unity Web build (`Graphics/` beside the exe, or `unity/Builds/Web` in dev)
//! over the asynchronous custom protocol `genesis-graphic`. Keeping the ~100 MB WebGL bundle outside
//! `frontendDist` avoids bloating the executable and lets Unity Web builds be updated independently.

use std::path::{Path, PathBuf};
use tauri::http::{header, Method, Request, Response, StatusCode};
use tauri::UriSchemeResponder;

pub const SCHEME: &str = "genesis-graphic";

/// Base URL exposed to the Web shell. Windows WebView2 maps custom schemes to `http://<scheme>.localhost`.
pub fn base_url() -> &'static str {
    #[cfg(target_os = "windows")]
    {
        "http://genesis-graphic.localhost/"
    }
    #[cfg(not(target_os = "windows"))]
    {
        "genesis-graphic://localhost/"
    }
}

/// Resolve the Unity Web build directory:
/// 1. `GENESIS_WEB_GRAPHIC_DIR` if explicitly set.
/// 2. `<bundle>/Contents/Resources/Graphics` when running from a macOS `.app/Contents/MacOS` bundle.
/// 3. `<exe dir>/Graphics` when it contains `build.json` (Windows/flat packaged layout).
/// 4. `<repo>/unity/Builds/Web` in debug builds when it contains `build.json`.
pub fn resolve_root() -> Option<PathBuf> {
    if let Some(dir) = std::env::var_os("GENESIS_WEB_GRAPHIC_DIR").filter(|v| !v.is_empty()) {
        let path = PathBuf::from(dir);
        if path.is_dir() {
            return Some(path);
        }
    }
    let exe_dir = std::env::current_exe().ok().and_then(|exe| exe.parent().map(Path::to_path_buf));
    if let Some(packaged) = exe_dir.as_deref().and_then(resolve_packaged_root) {
        return Some(packaged);
    }
    #[cfg(debug_assertions)]
    {
        let dev = PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("../../unity/Builds/Web");
        if dev.join("build.json").is_file() {
            return Some(dev);
        }
    }
    None
}

fn resolve_packaged_root(exe_dir: &Path) -> Option<PathBuf> {
    if let Some(contents) = crate::process::macos_bundle_contents_dir(exe_dir) {
        let resources = contents.join("Resources").join("Graphics");
        if resources.join("build.json").is_file() {
            return Some(resources);
        }
    }
    let adjacent = exe_dir.join("Graphics");
    adjacent.join("build.json").is_file().then_some(adjacent)
}

pub fn handle_request(root: Option<PathBuf>, request: Request<Vec<u8>>, responder: UriSchemeResponder) {
    tauri::async_runtime::spawn_blocking(move || {
        responder.respond(build_response(root.as_deref(), &request));
    });
}

fn build_response(root: Option<&Path>, request: &Request<Vec<u8>>) -> Response<Vec<u8>> {
    let origin = request
        .headers()
        .get(header::ORIGIN)
        .and_then(|value| value.to_str().ok())
        .filter(|value| is_allowed_origin(value));

    if request.method() == Method::OPTIONS {
        let mut builder = Response::builder()
            .status(StatusCode::NO_CONTENT)
            .header(header::ACCESS_CONTROL_ALLOW_METHODS, "GET, HEAD, OPTIONS")
            .header(header::ACCESS_CONTROL_ALLOW_HEADERS, "*");
        builder = apply_cors(builder, origin);
        return builder.body(Vec::new()).unwrap_or_else(|_| empty(StatusCode::INTERNAL_SERVER_ERROR));
    }

    if request.method() != Method::GET && request.method() != Method::HEAD {
        return text_response(StatusCode::METHOD_NOT_ALLOWED, origin, "method not allowed");
    }

    let Some(root) = root else {
        return text_response(StatusCode::NOT_FOUND, origin, "web graphic build not found");
    };

    let raw_path = request.uri().path();
    let Some(relative) = sanitize_relative_path(raw_path) else {
        return text_response(StatusCode::FORBIDDEN, origin, "invalid path");
    };

    let Ok(canonical_root) = std::fs::canonicalize(root) else {
        return text_response(StatusCode::NOT_FOUND, origin, "web graphic root unavailable");
    };
    let candidate = canonical_root.join(&relative);
    let canonical_file = match std::fs::canonicalize(&candidate) {
        Ok(path) if path.starts_with(&canonical_root) && path.is_file() => path,
        Ok(_) => return text_response(StatusCode::FORBIDDEN, origin, "path outside graphic root"),
        Err(err) if err.kind() == std::io::ErrorKind::NotFound => {
            return text_response(StatusCode::NOT_FOUND, origin, "not found");
        }
        Err(_) => return text_response(StatusCode::INTERNAL_SERVER_ERROR, origin, "failed to resolve file"),
    };

    let bytes = match std::fs::read(&canonical_file) {
        Ok(data) => data,
        Err(_) => return text_response(StatusCode::INTERNAL_SERVER_ERROR, origin, "failed to read file"),
    };

    let file_name = canonical_file.file_name().and_then(|n| n.to_str()).unwrap_or_default();
    let content_type = mime_type(file_name);
    let is_gzip = is_gzip_compressed(file_name, &bytes);
    let cache_control = if file_name.eq_ignore_ascii_case("build.json") {
        "no-store"
    } else {
        "no-cache"
    };

    let mut builder = Response::builder()
        .status(StatusCode::OK)
        .header(header::CONTENT_TYPE, content_type)
        .header(header::CACHE_CONTROL, cache_control)
        .header(header::CONTENT_LENGTH, bytes.len().to_string());
    if is_gzip {
        builder = builder.header(header::CONTENT_ENCODING, "gzip");
    }
    builder = apply_cors(builder, origin);

    let body = if request.method() == Method::HEAD {
        Vec::new()
    } else {
        bytes
    };
    builder.body(body).unwrap_or_else(|_| empty(StatusCode::INTERNAL_SERVER_ERROR))
}

fn apply_cors(mut builder: tauri::http::response::Builder, origin: Option<&str>) -> tauri::http::response::Builder {
    if let Some(origin) = origin {
        builder = builder
            .header(header::ACCESS_CONTROL_ALLOW_ORIGIN, origin)
            .header(header::VARY, "Origin");
    }
    builder
}

fn text_response(status: StatusCode, origin: Option<&str>, message: &str) -> Response<Vec<u8>> {
    let builder = apply_cors(
        Response::builder()
            .status(status)
            .header(header::CONTENT_TYPE, "text/plain; charset=utf-8"),
        origin,
    );
    builder
        .body(message.as_bytes().to_vec())
        .unwrap_or_else(|_| empty(StatusCode::INTERNAL_SERVER_ERROR))
}

fn empty(status: StatusCode) -> Response<Vec<u8>> {
    Response::builder().status(status).body(Vec::new()).unwrap()
}

fn is_allowed_origin(origin: &str) -> bool {
    matches!(origin, "http://tauri.localhost" | "https://tauri.localhost" | "tauri://localhost")
        || (cfg!(debug_assertions) && matches!(origin, "http://localhost:1420" | "http://127.0.0.1:1420"))
}

/// Decode percent-escaped path segments and reject empty, dot, colon, backslash, or parent-traversing paths.
fn sanitize_relative_path(raw: &str) -> Option<PathBuf> {
    let decoded = percent_decode(raw)?;
    let trimmed = decoded.trim_start_matches('/');
    if trimmed.is_empty() || trimmed.contains('\\') || trimmed.contains('\0') {
        return None;
    }
    let mut out = PathBuf::new();
    for segment in trimmed.split('/') {
        if segment.is_empty() || segment == "." || segment == ".." || segment.contains(':') {
            return None;
        }
        out.push(segment);
    }
    (!out.as_os_str().is_empty()).then_some(out)
}

fn percent_decode(input: &str) -> Option<String> {
    let bytes = input.as_bytes();
    let mut out = Vec::with_capacity(bytes.len());
    let mut i = 0;
    while i < bytes.len() {
        if bytes[i] == b'%' {
            if i + 2 >= bytes.len() {
                return None;
            }
            let hi = hex_digit(bytes[i + 1])?;
            let lo = hex_digit(bytes[i + 2])?;
            out.push((hi << 4) | lo);
            i += 3;
        } else {
            out.push(bytes[i]);
            i += 1;
        }
    }
    String::from_utf8(out).ok()
}

fn hex_digit(byte: u8) -> Option<u8> {
    match byte {
        b'0'..=b'9' => Some(byte - b'0'),
        b'a'..=b'f' => Some(byte - b'a' + 10),
        b'A'..=b'F' => Some(byte - b'A' + 10),
        _ => None,
    }
}

/// Identify MIME type after stripping Unity's `.unityweb` / `.gz` container suffix so browsers decode gzip natively.
fn mime_type(file_name: &str) -> &'static str {
    let lower = file_name.to_ascii_lowercase();
    let stripped = lower
        .strip_suffix(".unityweb")
        .or_else(|| lower.strip_suffix(".gz"))
        .unwrap_or(&lower);
    if stripped.ends_with(".js") {
        "application/javascript; charset=utf-8"
    } else if stripped.ends_with(".wasm") {
        "application/wasm"
    } else if stripped.ends_with(".json") {
        "application/json; charset=utf-8"
    } else if stripped.ends_with(".css") {
        "text/css; charset=utf-8"
    } else if stripped.ends_with(".html") {
        "text/html; charset=utf-8"
    } else if stripped.ends_with(".png") {
        "image/png"
    } else if stripped.ends_with(".ico") {
        "image/x-icon"
    } else if stripped.ends_with(".svg") {
        "image/svg+xml"
    } else {
        "application/octet-stream"
    }
}

/// Match gzip magic bytes (`1f 8b`) on compressed Unity Web artifacts rather than assuming compression format by name alone.
fn is_gzip_compressed(file_name: &str, bytes: &[u8]) -> bool {
    let lower = file_name.to_ascii_lowercase();
    (lower.ends_with(".unityweb") || lower.ends_with(".gz")) && bytes.len() >= 2 && bytes[0] == 0x1f && bytes[1] == 0x8b
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn sanitize_rejects_traversal_and_invalid_paths() {
        assert_eq!(sanitize_relative_path("/build.json"), Some(PathBuf::from("build.json")));
        assert_eq!(
            sanitize_relative_path("/Build/Web.wasm.unityweb"),
            Some(PathBuf::from("Build").join("Web.wasm.unityweb"))
        );
        assert_eq!(sanitize_relative_path("/Build/a%20b.data"), Some(PathBuf::from("Build").join("a b.data")));
        for bad in ["", "/", "/../secret", "/Build/../../secret", "/%2e%2e/secret", "/Build\\Web.wasm", "/a/./b"] {
            assert_eq!(sanitize_relative_path(bad), None, "{bad}");
        }
    }

    #[test]
    fn mime_and_gzip_match_unity_web_artifacts() {
        assert_eq!(mime_type("Web.loader.js"), "application/javascript; charset=utf-8");
        assert_eq!(mime_type("Web.framework.js.unityweb"), "application/javascript; charset=utf-8");
        assert_eq!(mime_type("Web.wasm.unityweb"), "application/wasm");
        assert_eq!(mime_type("Web.data.unityweb"), "application/octet-stream");
        assert_eq!(mime_type("build.json"), "application/json; charset=utf-8");
        assert!(is_gzip_compressed("Web.wasm.unityweb", &[0x1f, 0x8b, 0x08]));
        assert!(!is_gzip_compressed("Web.wasm.unityweb", &[0x00, 0x61, 0x73, 0x6d]));
        assert!(!is_gzip_compressed("Web.loader.js", &[0x1f, 0x8b]));
    }

    #[test]
    fn allowed_origins_exclude_untrusted_hosts() {
        assert!(is_allowed_origin("http://tauri.localhost"));
        assert!(is_allowed_origin("https://tauri.localhost"));
        assert!(is_allowed_origin("tauri://localhost"));
        assert!(!is_allowed_origin("https://example.com"));
        assert!(!is_allowed_origin("http://localhost:8080"));
    }

    #[test]
    fn resolve_packaged_root_prefers_macos_bundle_resources_then_adjacent() {
        let base = std::env::temp_dir().join(format!("genesis-web-graphic-test-{}", uuid::Uuid::new_v4()));
        let macos_dir = base.join("City Genesis.app/Contents/MacOS");
        let resources_dir = base.join("City Genesis.app/Contents/Resources/Graphics");
        let adjacent_dir = macos_dir.join("Graphics");
        std::fs::create_dir_all(&resources_dir).unwrap();
        std::fs::create_dir_all(&adjacent_dir).unwrap();

        std::fs::write(adjacent_dir.join("build.json"), b"{}").unwrap();
        assert_eq!(resolve_packaged_root(&macos_dir), Some(adjacent_dir));

        std::fs::write(resources_dir.join("build.json"), b"{}").unwrap();
        assert_eq!(resolve_packaged_root(&macos_dir), Some(resources_dir));

        let _ = std::fs::remove_dir_all(&base);
    }
}
