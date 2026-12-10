mod live_world;
fn main() {
    let path = std::env::args().nth(1).expect("public live-world fixture");
    println!(
        "{}",
        serde_json::to_string_pretty(&live_world::trace(std::path::Path::new(&path))).unwrap()
    );
}
