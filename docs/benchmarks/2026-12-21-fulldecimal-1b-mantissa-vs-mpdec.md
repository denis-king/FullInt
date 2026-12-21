# FullDecimal stage 1b: the binary mantissa against libmpdec (C++), 2026-12-21

Each FullDecimal operation as FullDecimal will do it (FullInt's public methods on the binary
mantissa) against libmpdec 4.0.1's own operation on the same values (base-10^19 words). Windows x64,
MSVC Release, FullInt C++ 1.0.0 (preview.2 tree), libmpdec built from source with its Makefile.vc
(/O2); one core pinned, high priority; batches of >= 3 ms, the minimum over rounds, the two sides
interleaved. Every result was compared with libmpdec's (digits and exponent): 0 mismatches.
Source: `FullDecimal/FullDecimal.Cpp/bench/mantissa_vs_mpdec.cpp`; raw numbers: the `.csv` beside.

`mpd/FI` > 1: FullInt is faster. D = the operands' digits.

| op | meaning |
|---|---|
| add | a + b, same scale |
| align7 / alignhalf / alignfull | a (scale k) + b (scale 0) with k = 7, D/2, D: b aligned by 10^k first |
| round7 / roundhalf / roundmost | cut k digits, HalfEven, k = 7, D/2, D − 7 |
| digits | the digit count (libmpdec keeps it in the value) |
| tostr / parse | the coefficient's digits as text, and back |
| mul | a × b, exact |
| div | a / b to exactly D digits, HalfEven |

| op        |  words |  digits |    FullInt |   libmpdec | mpd/FI |
|---|---|---|---|---|---|
| add       |      1 |      19 |     5.1 ns |    17.9 ns |   3.48 |
| align7    |      1 |      19 |    12.1 ns |    27.5 ns |   2.27 |
| alignhalf |      1 |      19 |    12.1 ns |    27.7 ns |   2.28 |
| alignfull |      1 |      19 |    12.1 ns |    26.7 ns |   2.21 |
| round7    |      1 |      19 |    10.4 ns |    15.5 ns |   1.49 |
| roundhalf |      1 |      19 |    10.1 ns |    15.8 ns |   1.57 |
| roundmost |      1 |      19 |    15.0 ns |    19.9 ns |   1.33 |
| digits    |      1 |      19 |     3.3 ns |     1.5 ns |   0.44 |
| tostr     |      1 |      19 |    64.6 ns |    76.6 ns |   1.19 |
| parse     |      1 |      19 |    49.1 ns |    69.6 ns |   1.42 |
| mul       |      1 |      19 |     5.3 ns |    16.5 ns |   3.09 |
| div       |      1 |      19 |    31.7 ns |   170.7 ns |   5.39 |
| add       |      4 |      77 |     4.7 ns |    22.9 ns |   4.83 |
| align7    |      4 |      77 |    16.2 ns |    37.7 ns |   2.32 |
| alignhalf |      4 |      77 |    27.6 ns |    34.0 ns |   1.23 |
| alignfull |      4 |      77 |    31.1 ns |    43.3 ns |   1.39 |
| round7    |      4 |      77 |    20.1 ns |    30.9 ns |   1.54 |
| roundhalf |      4 |      77 |    70.9 ns |    24.1 ns |   0.34 |
| roundmost |      4 |      77 |    49.2 ns |    23.4 ns |   0.47 |
| digits    |      4 |      77 |     8.8 ns |     1.5 ns |   0.16 |
| tostr     |      4 |      77 |   144.5 ns |   190.8 ns |   1.32 |
| parse     |      4 |      77 |   119.6 ns |   249.2 ns |   2.08 |
| mul       |      4 |      77 |    13.8 ns |   196.2 ns |  14.21 |
| div       |      4 |      77 |    84.9 ns |   323.4 ns |   3.81 |
| add       |     16 |     307 |     9.0 ns |    37.1 ns |   4.13 |
| align7    |     16 |     307 |    25.4 ns |    78.8 ns |   3.10 |
| alignhalf |     16 |     307 |    81.1 ns |    85.6 ns |   1.06 |
| alignfull |     16 |     307 |   142.3 ns |    89.2 ns |   0.63 |
| round7    |     16 |     307 |   119.6 ns |    50.6 ns |   0.42 |
| roundhalf |     16 |     307 |   114.5 ns |    31.8 ns |   0.28 |
| roundmost |     16 |     307 |    59.4 ns |    20.7 ns |   0.35 |
| digits    |     16 |     307 |     4.1 ns |     1.5 ns |   0.37 |
| tostr     |     16 |     307 |   566.5 ns |   614.4 ns |   1.08 |
| parse     |     16 |     307 |   432.5 ns |    1.04 us |   2.40 |
| mul       |     16 |     307 |   113.3 ns |    1.21 us |  10.70 |
| div       |     16 |     307 |   353.0 ns |    2.05 us |   5.80 |
| add       |     64 |    1233 |    20.1 ns |    99.3 ns |   4.93 |
| align7    |     64 |    1233 |    52.9 ns |   260.3 ns |   4.92 |
| alignhalf |     64 |    1233 |   723.2 ns |   271.1 ns |   0.37 |
| alignfull |     64 |    1233 |    2.12 us |   304.2 ns |   0.14 |
| round7    |     64 |    1233 |   307.5 ns |   147.7 ns |   0.48 |
| roundhalf |     64 |    1233 |   623.7 ns |    89.5 ns |   0.14 |
| roundmost |     64 |    1233 |   621.2 ns |    15.8 ns |   0.03 |
| digits    |     64 |    1233 |    25.3 ns |     1.5 ns |   0.06 |
| tostr     |     64 |    1233 |    3.79 us |    2.38 us |   0.63 |
| parse     |     64 |    1233 |    2.40 us |    3.85 us |   1.61 |
| mul       |     64 |    1233 |    1.26 us |   18.38 us |  14.55 |
| div       |     64 |    1233 |    3.95 us |   25.06 us |   6.35 |
| add       |    256 |    4932 |    69.2 ns |   361.1 ns |   5.22 |
| align7    |    256 |    4932 |   171.6 ns |   884.6 ns |   5.15 |
| alignhalf |    256 |    4932 |    9.12 us |   894.7 ns |   0.10 |
| alignfull |    256 |    4932 |   16.68 us |   854.7 ns |   0.05 |
| round7    |    256 |    4932 |   878.9 ns |   520.1 ns |   0.59 |
| roundhalf |    256 |    4932 |    8.83 us |   358.5 ns |   0.04 |
| roundmost |    256 |    4932 |    5.35 us |    19.7 ns |   0.00 |
| digits    |    256 |    4932 |     5.5 ns |     2.1 ns |   0.37 |
| tostr     |    256 |    4932 |   26.92 us |   10.54 us |   0.39 |
| parse     |    256 |    4932 |   15.51 us |   15.03 us |   0.97 |
| mul       |    256 |    4932 |   11.24 us |  204.86 us |  18.22 |
| div       |    256 |    4932 |   38.60 us |  626.05 us |  16.22 |
| add       |   1024 |   19728 |   271.5 ns |    1.43 us |   5.25 |
| align7    |   1024 |   19728 |   763.0 ns |    3.75 us |   4.92 |
| alignhalf |   1024 |   19728 |   93.84 us |    3.80 us |   0.04 |
| alignfull |   1024 |   19728 |  138.35 us |    3.64 us |   0.03 |
| round7    |   1024 |   19728 |    4.24 us |    2.03 us |   0.48 |
| roundhalf |   1024 |   19728 |   80.33 us |    1.07 us |   0.01 |
| roundmost |   1024 |   19728 |   39.54 us |    19.2 ns |   0.00 |
| digits    |   1024 |   19728 |    29.9 ns |     1.5 ns |   0.05 |
| tostr     |   1024 |   19728 |  225.48 us |   42.89 us |   0.19 |
| parse     |   1024 |   19728 |  146.87 us |   79.96 us |   0.54 |
| mul       |   1024 |   19728 |   84.13 us |    1.93 ms |  22.94 |
| div       |   1024 |   19728 |  348.87 us |    7.39 ms |  21.17 |
| add       |   4096 |   78912 |    1.33 us |    5.93 us |   4.44 |
| align7    |   4096 |   78912 |    3.19 us |   14.29 us |   4.48 |
| alignhalf |   4096 |   78912 |  551.86 us |   14.07 us |   0.03 |
| alignfull |   4096 |   78912 |  716.27 us |   15.91 us |   0.02 |
| round7    |   4096 |   78912 |   14.81 us |    8.56 us |   0.58 |
| roundhalf |   4096 |   78912 |  519.58 us |    6.32 us |   0.01 |
| roundmost |   4096 |   78912 |  315.91 us |    22.9 ns |   0.00 |
| digits    |   4096 |   78912 |    34.3 ns |     1.5 ns |   0.04 |
| tostr     |   4096 |   78912 |    1.53 ms |  166.36 us |   0.11 |
| parse     |   4096 |   78912 |  900.23 us |  273.33 us |   0.30 |
| mul       |   4096 |   78912 |  392.28 us |    8.85 ms |  22.56 |
| div       |   4096 |   78912 |    1.79 ms |   34.04 ms |  18.98 |
| add       |  10000 |  192659 |    3.17 us |   14.18 us |   4.47 |
| align7    |  10000 |  192659 |    6.96 us |   31.76 us |   4.57 |
| alignhalf |  10000 |  192659 |    1.61 ms |   30.55 us |   0.02 |
| alignfull |  10000 |  192659 |    2.07 ms |   32.65 us |   0.02 |
| round7    |  10000 |  192659 |   34.58 us |   20.31 us |   0.59 |
| roundhalf |  10000 |  192659 |    2.04 ms |   14.35 us |   0.01 |
| roundmost |  10000 |  192659 |    1.05 ms |    19.4 ns |   0.00 |
| digits    |  10000 |  192659 |     4.0 ns |     1.5 ns |   0.38 |
| tostr     |  10000 |  192659 |    6.04 ms |  432.33 us |   0.07 |
| parse     |  10000 |  192659 |    2.83 ms |  656.20 us |   0.23 |
| mul       |  10000 |  192659 |    1.00 ms |   15.13 ms |  15.12 |
| div       |  10000 |  192659 |    5.60 ms |   76.67 ms |  13.70 |
