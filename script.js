function dctButterflyCodegen(N) {
  const s = (k) => (k === 0 ? 1 / Math.sqrt(2) : 1);

  const sFormula = (k) => (k === 0 ? "(1 / Math.Sqrt(2.0))" : "1.0");

  const coef = (n, k) =>
    Math.sqrt(2 / N) * s(k) * Math.cos((Math.PI * (n + 0.5) * k) / N);

  const coefFormula = (n, k) =>
    `Math.Sqrt(1.0/${N / 2}.0) * ${sFormula(k)} * Math.Cos(Math.PI*${k} * ${2 * n + 1}.0 / ${2 * N}.0)`;

  const mat = Array.from({ length: N }, (_, n) =>
    Array.from({ length: N }, (_, k) => coef(n, k)),
  );

  const variables = new Map();

  const variableDefs = new Map();

  const varMat = Array.from({ length: N }, () => Array.from({ length: N }));

  for (let i = 0; i < N; i++) {
    for (let j = 0; j < N; j++) {
      // const c = mat[i][j];
      const c = coef(i, j);
      if (variables.has(c.toFixed(6))) {
        varMat[i][j] = [1, variables.get(c.toFixed(6))];
      } else if (variables.has((-c).toFixed(6))) {
        varMat[i][j] = [-1, variables.get((-c).toFixed(6))];
      } else {
        const varName = "c" + variables.size;
        variables.set(c.toFixed(6), varName);
        variableDefs.set(varName, coefFormula(i, j));
        varMat[i][j] = [1, varName];
      }
    }
  }

  console.log("\nOriginal coefficient matrix:\n");
  mat.forEach((row) => console.log(row.map((c) => c.toFixed(2)).join(", ")));

  console.log("\nReduced coefficient matrix:\n");
  varMat.forEach((row) =>
    console.log(
      row.map(([sign, name]) => (sign === 1 ? "" : "-") + name).join(", "),
    ),
  );

  console.log("\nCoefficient mapping:\n");
  variables.forEach((value, key) =>
    console.log(`private double ${value} = ${variableDefs.get(value)};`),
  );

  console.log("\nFormulas for computing DCT using reduced coefficients:\n");

  for (let i = 0; i < N; i++) {
    // Find optimized formula for X[i]
    const terms = {};

    for (let j = 0; j < N; j++) {
      const [sign, name] = varMat[j][i];
      if (!terms[name]) terms[name] = [];
      terms[name].push([sign, "x" + j]);
    }

    const formulaParts = [];

    for (const [name, xs] of Object.entries(terms)) {
      const formula = xs
        .slice(1)
        .reduce(
          (acc, [sign, x]) => acc + (sign === 1 ? " + " : " - ") + x,
          xs[0][0] === 1 ? xs[0][1] : "-" + xs[0][1],
        );

      formulaParts.push(`(${formula}) * ${name}`);
    }

    console.log(`X${i} = ${formulaParts.join(" + ")}`);
  }

  /*
    4X4 DCT matrix

    0.50, 0.65, 0.50, 0.27
    0.50, 0.27, -0.50, -0.65
    0.50, -0.27, -0.50, 0.65
    0.50, -0.65, 0.50, -0.27

    reduced coefficient matrix

    c0, c1, c0, c2
    c0, c2, -c0, -c1
    c0, -c2, -c0, c1
    c0, -c1, c0, -c2

    coefficient mapping

    c0 = 0.500000
    c1 = 0.653281
    c2 = 0.270598

    Naive DCT formula

    X0 = c0 * x0 + c0 * x1 + c0 * x2 + c0 * x3
    X1 = c1 * x0 + c2 * x1 + -c2 * x2 + -c1 * x3
    X2 = c0 * x0 + -c0 * x1 + -c0 * x2 + c0 * x3
    X3 = c2 * x0 + -c1 * x1 + c1 * x2 + -c2 * x3

    Optimized 1 DCT formula

    X0 = (x0 + x1 + x2 + x3) * c0
    X1 = (x0 - x3) * c1 + (x1 - x2) * c2
    X2 = (x0 + x3 - x1 - x2) * c0
    X3 = (x0 - x3) * c2 + (x2 - x1) * c1

    Optimized 2 DCT formula

    S0 = x0 + x3
    S1 = x1 + x2
    D0 = x0 - x3
    D1 = x1 - x2

    X0 = (S0 + S1) * c0
    X2 = (S0 - S1) * c0
    X1 = (D0) * c1 + (D1) * c2
    X3 = (D0) * c2 - (D1) * c1

    8x8 DCT

    Original coefficient matrix:

    0.35, 0.49, 0.46, 0.42, 0.35, 0.28, 0.19, 0.10
    0.35, 0.42, 0.19, -0.10, -0.35, -0.49, -0.46, -0.28
    0.35, 0.28, -0.19, -0.49, -0.35, 0.10, 0.46, 0.42
    0.35, 0.10, -0.46, -0.28, 0.35, 0.42, -0.19, -0.49
    0.35, -0.10, -0.46, 0.28, 0.35, -0.42, -0.19, 0.49
    0.35, -0.28, -0.19, 0.49, -0.35, -0.10, 0.46, -0.42
    0.35, -0.42, 0.19, 0.10, -0.35, 0.49, -0.46, 0.28
    0.35, -0.49, 0.46, -0.42, 0.35, -0.28, 0.19, -0.10

    Reduced coefficient matrix:

    c0, c1, c2, c3, c0, c4, c5, c6
    c0, c3, c5, -c6, -c0, -c1, -c2, -c4
    c0, c4, -c5, -c1, -c0, c6, c2, c3
    c0, c6, -c2, -c4, c0, c3, -c5, -c1
    c0, -c6, -c2, c4, c0, -c3, -c5, c1
    c0, -c4, -c5, c1, -c0, -c6, c2, -c3
    c0, -c3, c5, c6, -c0, c1, -c2, c4
    c0, -c1, c2, -c3, c0, -c4, c5, -c6

    Coefficient mapping:

    c0 = 0.353553, sqrt(1 / 4) * 0.7071067811865475 * cos(PI*0 * 1 / 16)
    c1 = 0.490393, sqrt(1 / 4) * 1 * cos(PI*1 * 1 / 16)
    c2 = 0.461940, sqrt(1 / 4) * 1 * cos(PI*2 * 1 / 16)
    c3 = 0.415735, sqrt(1 / 4) * 1 * cos(PI*3 * 1 / 16)
    c4 = 0.277785, sqrt(1 / 4) * 1 * cos(PI*5 * 1 / 16)
    c5 = 0.191342, sqrt(1 / 4) * 1 * cos(PI*6 * 1 / 16)
    c6 = 0.097545, sqrt(1 / 4) * 1 * cos(PI*7 * 1 / 16)

    Formulas for computing DCT using reduced coefficients:

    X0 = (x0 + x1 + x2 + x3 + x4 + x5 + x6 + x7) * c0
    X1 = (x0 - x7) * c1 + (x1 - x6) * c3 + (x2 - x5) * c4 + (x3 - x4) * c6
    X2 = (x0 - x3 - x4 + x7) * c2 + (x1 - x2 - x5 + x6) * c5
    X3 = (x0 - x7) * c3 + (-x1 + x6) * c6 + (-x2 + x5) * c1 + (-x3 + x4) * c4
    X4 = (x0 - x1 - x2 + x3 + x4 - x5 - x6 + x7) * c0
    X5 = (x0 - x7) * c4 + (-x1 + x6) * c1 + (x2 - x5) * c6 + (x3 - x4) * c3
    X6 = (x0 - x3 - x4 + x7) * c5 + (-x1 + x2 + x5 - x6) * c2
    X7 = (x0 - x7) * c6 + (-x1 + x6) * c4 + (x2 - x5) * c3 + (-x3 + x4) * c1

    Optimized 2 DCT formula:

    S0 = x0 + x7
    S1 = x1 + x6
    S2 = x2 + x5
    S3 = x3 + x4

    D0 = x0 - x7
    D1 = x1 - x6
    D2 = x2 - x5
    D3 = x3 - x4

    SS0 = S0 + S3
    SS1 = S1 + S2
    SS2 = S0 - S3
    SS3 = S1 - S2

    X0 = (SS0 + SS1) * c0
    X1 = (D0 * c1 + D3 * c6) + (D1 * c3 + D2 * c4)
    X2 = SS2 * c2 + SS3 * c5
    X3 = (D0 * c3 - D3 * c4) - (D2 * c1 + D1 * c6)
    X4 = (SS0 - SS1) * c0
    X5 = (D0 * c4 + D3 * c3) - (D1 * c1 - D2 * c6)
    X6 = SS2 * c5 - SS3 * c2
    X7 = (D0 * c6 - D3 * c1) + (D2 * c3 - D1 * c4)
  */
}

dctButterflyCodegen(8);
