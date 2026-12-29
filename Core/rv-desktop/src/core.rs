use std::net::IpAddr;

pub fn overlaps((a, la): (IpAddr, u8), (b, lb): (IpAddr, u8)) -> bool {
    let len = u32::from(la.min(lb));
    match (a, b) {
        (IpAddr::V4(a), IpAddr::V4(b)) => {
            let m = u32::MAX.checked_shl(32 - len.min(32)).unwrap_or(0);
            u32::from(a) & m == u32::from(b) & m
        }
        (IpAddr::V6(a), IpAddr::V6(b)) => {
            let m = u128::MAX.checked_shl(128 - len.min(128)).unwrap_or(0);
            u128::from(a) & m == u128::from(b) & m
        }
        _ => false,
    }
}

pub fn covers(outer: (IpAddr, u8), inner: (IpAddr, u8)) -> bool {
    outer.1 <= inner.1 && overlaps(outer, inner)
}
