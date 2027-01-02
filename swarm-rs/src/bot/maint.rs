//! Maintenance countdown parser (1-to-1 port of Mod PC `MaintenanceGuard.cs` & Up Zin `maint_stamina.rs`).

use crate::text::fold_vi;

const FEATURE_ONLY_KEYWORDS: &[&str] = &[
    "kygui",
    "napthe",
    "napngoc",
    "dangky",
    "doimatkhau",
    "baove",
    "chatthegioi",
];

/// Strict parser mirroring Mod PC's `MaintenanceGuard.TryParseMaintenanceRemainingSeconds`:
/// - Ignores player chat (`"Player: ..."`, `"nói:"`, `"[chat]"`).
/// - Ignores feature-only maintenance notices (`ký gửi`, `nạp thẻ`, `đăng ký`, ...).
/// - Returns `Some(0)` for active / imminent maintenance (`đang bảo trì`, `server đóng cửa`).
/// - Returns `Some(secs > 0)` when a server shutdown countdown (`giờ / phút / giây`) is found.
/// - Returns `None` for normal notices or wall-clock-only notices (`lúc 03h30`).
pub fn parse_maintenance_remaining_secs(raw: &str) -> Option<i32> {
    let trimmed = raw.trim();
    if trimmed.is_empty() || trimmed.len() > 260 {
        return None;
    }
    let low = trimmed.to_lowercase();
    if let Some(colon) = low.find(':') {
        let prefix = fold_vi(&low[..colon]);
        let is_sys_prefix = prefix.contains("thongbao")
            || prefix.contains("hethong")
            || prefix.contains("admin")
            || prefix.contains("server")
            || prefix.contains("maychu")
            || prefix.contains("baotri")
            || prefix.contains("notice")
            || prefix.contains("system");
        if !is_sys_prefix {
            return None;
        }
    }
    if low.contains("nói:") || low.contains("noi:") || low.contains("[chat]") {
        return None;
    }

    let f = fold_vi(trimmed);
    for kw in FEATURE_ONLY_KEYWORDS {
        if f.contains(kw) {
            return None;
        }
    }

    let has_maint = f.contains("baotri")
        || f.contains("maintenance")
        || f.contains("maychusetat")
        || f.contains("serversetat")
        || f.contains("hethongsetat")
        || f.contains("tamdongserver")
        || f.contains("tamdongmaychu")
        || f.contains("khoidonglaiserver")
        || f.contains("khoidonglaimaychu")
        || (f.contains("server") && f.contains("dongcua"));
    if !has_maint {
        return None;
    }

    let has_active_phrase = f.contains("dangbaotri")
        || f.contains("vuilongquaylaisau")
        || f.contains("serverdongcua")
        || f.contains("maychudongcua")
        || f.contains("hethongdangbaotri")
        || f.contains("undermaintenance");

    if let Some(secs) = extract_duration_seconds(&low) {
        if secs > 0 && secs <= 6 * 3600 {
            return Some(secs);
        }
    }

    if has_active_phrase || f.contains("ngaybaygio") || f.contains("tronggiaylat") {
        return Some(0);
    }

    None
}

fn extract_duration_seconds(low: &str) -> Option<i32> {
    let f = fold_vi(low);
    let is_wall_clock_only = (f.contains("luc") || f.contains("vaoluc") || f.contains("tu0"))
        && !f.contains("sau")
        && !f.contains("con")
        && !f.contains("trong");
    if is_wall_clock_only {
        return None;
    }

    let chars: Vec<char> = low.chars().collect();
    let n = chars.len();
    let mut i = 0usize;
    let mut total_secs: i32 = 0;
    let mut matched_any = false;

    while i < n {
        if !chars[i].is_ascii_digit() {
            i += 1;
            continue;
        }
        let start = i;
        while i < n && chars[i].is_ascii_digit() {
            i += 1;
        }
        let num_str: String = chars[start..i].iter().collect();
        let Ok(val) = num_str.parse::<i32>() else {
            continue;
        };
        let mut j = i;
        while j < n && chars[j].is_whitespace() {
            j += 1;
        }
        let ustart = j;
        while j < n && chars[j].is_alphabetic() {
            j += 1;
        }
        if j == ustart {
            continue;
        }
        let unit_raw: String = chars[ustart..j].iter().collect();
        let unit = fold_vi(&unit_raw);

        let digit_after_unit = j < n && chars[j].is_ascii_digit();
        if (unit == "h" || unit == "gio") && digit_after_unit {
            continue;
        }

        match unit.as_str() {
            "gio" | "tieng" | "h" | "hr" | "hour" | "hours" if (1..=6).contains(&val) => {
                total_secs = total_secs.saturating_add(val * 3600);
                matched_any = true;
            }
            "phut" | "p" | "m" | "min" | "mins" | "minute" | "minutes" if (1..=360).contains(&val) => {
                total_secs = total_secs.saturating_add(val * 60);
                matched_any = true;
            }
            "giay" | "s" | "sec" | "secs" | "second" | "seconds" if (1..=3600).contains(&val) => {
                total_secs = total_secs.saturating_add(val);
                matched_any = true;
            }
            _ => {}
        }
        i = j;
    }

    if matched_any {
        Some(total_secs)
    } else {
        None
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn maint_parser_extracts_exact_countdown_and_filters_noise() {
        assert_eq!(parse_maintenance_remaining_secs("Server sẽ bảo trì sau 15 phút nữa"), Some(900));
        assert_eq!(parse_maintenance_remaining_secs("Thông báo: Máy chủ sẽ tắt sau 1 giờ 30 phút để bảo trì"), Some(5400));
        assert_eq!(parse_maintenance_remaining_secs("Hệ thống sẽ bảo trì trong 45 giây"), Some(45));
        assert_eq!(parse_maintenance_remaining_secs("Server đang bảo trì, vui lòng quay lại sau"), Some(0));
        assert_eq!(parse_maintenance_remaining_secs("Game đang bảo trì lúc 03h30"), Some(0));
        assert_eq!(parse_maintenance_remaining_secs("Thông báo: Bảo trì định kỳ lúc 03h30 hằng ngày"), None);
        assert_eq!(parse_maintenance_remaining_secs("goku123: server sẽ bảo trì sau 5 phút"), None);
        assert_eq!(parse_maintenance_remaining_secs("Hệ thống ký gửi sẽ bảo trì sau 10 phút"), None);
        assert_eq!(parse_maintenance_remaining_secs("Chức năng nạp thẻ đang bảo trì"), None);
    }
}
