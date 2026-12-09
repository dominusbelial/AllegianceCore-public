#![forbid(unsafe_code)]
mod driver;
fn main() {
    let mut args = std::env::args().skip(1);
    let first = args.next().expect("script.json or bench script.json");
    let bench = first == "bench";
    let path = if bench {
        args.next().expect("bench script.json")
    } else {
        first
    };
    let input: serde_json::Value = serde_json::from_slice(&std::fs::read(path).unwrap()).unwrap();
    if bench {
        driver::benchmark(&input);
    } else {
        print!("{}", driver::run(&input));
    }
}
