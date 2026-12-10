/**
 * Expression evaluator for parameter setup graph editing. Expressions come from general_params graph_formula in
 * the sheet. Since WebView CSP forbids eval, build functions with a small recursive descent parser. Accept only
 * numbers, variable names, arithmetic, exponentiation (^), parentheses, and FORMULA_FUNCTIONS calls. Precedence
 * follows -x^2 = -(x^2), with right-associative ^. Match the syntax and functions accepted by the
 * core when importing the parameter definitions.
 */

export type FormulaVars = Record<string, number>;
export type CompiledFormula = (vars: FormulaVars) => number;

const FORMULA_FUNCTIONS: Record<string, (...args: number[]) => number> = {
  exp: Math.exp,
  log: Math.log,
  sqrt: Math.sqrt,
  abs: Math.abs,
  min: Math.min,
  max: Math.max,
  pow: Math.pow,
};

type Token = { kind: "num"; value: number } | { kind: "name"; value: string } | { kind: "op"; value: string };

function tokenize(src: string): Token[] {
  const tokens: Token[] = [];
  const re = /\s*(?:(\d+\.?\d*(?:[eE][+-]?\d+)?|\.\d+(?:[eE][+-]?\d+)?)|([A-Za-z_][A-Za-z0-9_]*)|([-+*/^(),]))/y;
  let pos = 0;
  while (pos < src.length) {
    if (/^\s*$/.test(src.slice(pos))) break;
    re.lastIndex = pos;
    const m = re.exec(src);
    if (!m) throw new Error(`Unexpected token in formula: ${src.slice(pos)}`);
    if (m[1] !== undefined) tokens.push({ kind: "num", value: Number(m[1]) });
    else if (m[2] !== undefined) tokens.push({ kind: "name", value: m[2] });
    else tokens.push({ kind: "op", value: m[3] });
    pos = re.lastIndex;
  }
  return tokens;
}

export function compileFormula(src: string): CompiledFormula {
  const tokens = tokenize(src);
  let i = 0;
  const peekOp = (op: string) => tokens[i]?.kind === "op" && tokens[i].value === op;
  const expectOp = (op: string) => {
    if (!peekOp(op)) throw new Error(`Expected '${op}' in formula: ${src}`);
    i++;
  };

  function parseExpr(): CompiledFormula {
    let left = parseTerm();
    while (peekOp("+") || peekOp("-")) {
      const op = tokens[i++].value;
      const l = left, r = parseTerm();
      left = op === "+" ? (v) => l(v) + r(v) : (v) => l(v) - r(v);
    }
    return left;
  }

  function parseTerm(): CompiledFormula {
    let left = parseUnary();
    while (peekOp("*") || peekOp("/")) {
      const op = tokens[i++].value;
      const l = left, r = parseUnary();
      left = op === "*" ? (v) => l(v) * r(v) : (v) => l(v) / r(v);
    }
    return left;
  }

  function parseUnary(): CompiledFormula {
    if (peekOp("-")) {
      i++;
      const operand = parseUnary();
      return (v) => -operand(v);
    }
    if (peekOp("+")) {
      i++;
      return parseUnary();
    }
    return parsePower();
  }

  function parsePower(): CompiledFormula {
    const base = parsePrimary();
    if (!peekOp("^")) return base;
    i++;
    const exponent = parseUnary();
    return (v) => Math.pow(base(v), exponent(v));
  }

  function parsePrimary(): CompiledFormula {
    const tok = tokens[i++];
    if (!tok) throw new Error(`Unexpected end of formula: ${src}`);
    if (tok.kind === "num") {
      const value = tok.value;
      return () => value;
    }
    if (tok.kind === "name") {
      const name = tok.value;
      if (!peekOp("(")) return (v) => v[name] ?? NaN;
      const fn = FORMULA_FUNCTIONS[name];
      if (!fn) throw new Error(`Unsupported function in formula: ${name}`);
      i++;
      const args: CompiledFormula[] = [];
      if (!peekOp(")")) {
        args.push(parseExpr());
        while (peekOp(",")) {
          i++;
          args.push(parseExpr());
        }
      }
      expectOp(")");
      return (v) => fn(...args.map((a) => a(v)));
    }
    if (tok.value === "(") {
      const inner = parseExpr();
      expectOp(")");
      return inner;
    }
    throw new Error(`Unexpected token '${tok.value}' in formula: ${src}`);
  }

  const compiled = parseExpr();
  if (i < tokens.length) throw new Error(`Unexpected trailing token in formula: ${src}`);
  return compiled;
}
