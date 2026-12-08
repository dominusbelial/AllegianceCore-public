mod bench;
mod driver;
fn main() {
    let path = std::env::args().nth(1).expect("SCRIPT");
    let script = serde_json::from_slice(&std::fs::read(path).unwrap()).unwrap();
    if std::env::args().nth(2).as_deref() == Some("bench") {
        let args: Vec<_> = std::env::args().collect();
        bench::run(
            &script,
            args[3].parse().unwrap(),
            args[4].parse().unwrap(),
            args.len() > 5,
        );
    } else {
        print!("{}", driver::trace(&script));
    }
}
