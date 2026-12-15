### Resource comment: basic message shapes

## Group comment: simple values

# Single-line message
simple-message = Hello, world.

# Multi-line message: indentation is stripped, line breaks are kept
multiline-message =
    First line.
    Second line.
    Third line.

## Group comment: attributes

# Message with value and one attribute
ent-RedOxygenTank = oxygen tank
    .desc = A tank of oxygen. This one is red.

# Message with value and several attributes, one of them multi-line
ent-Complex = complex thing
    .desc = Short description.
    .suffix = Debug
    .long =
        This attribute spans
        multiple lines.

# Message that has attributes only (no value)
attribute-only =
    .label = Only a label
    .tooltip = Only a tooltip
