"""Gameplay shard filters and source hints for fixture timing."""

import ast
import re

TEST_ROOTS = ("Content.IntegrationTests/", "Content.CMU/IntegrationTests/")
# Ignore declaration-shaped prose while discovering C# namespaces and types.
CS_NONCODE = re.compile(r'''//[^\n]*|/\*.*?\*/|("{3,}).*?\1|@"(?:[^"]|"")*"|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*' ''', re.S | re.X)


def may_select(expression, namespace):
    """Whether a shard can contain a test under this namespace or fixture.

    Unknown method names or narrower fixture prefixes retain their shards.
    Exclusions still rule out whole features from catch-all groups.
    """
    namespace = namespace.rstrip(".") + "."
    tokens = re.findall(r"(?:FullyQualifiedName|Name)!?[~=][\w.]+|[()&|]", expression)
    if "".join(tokens) != re.sub(r"\s+", "", expression):
        return True
    index = 0

    def atom():
        nonlocal index
        token = tokens[index]
        index += 1
        if token == "(":
            value = expression_value()
            if index >= len(tokens) or tokens[index] != ")":
                raise ValueError("Unbalanced test filter")
            index += 1
            return value
        match = re.fullmatch(r"(FullyQualifiedName|Name)(!?[~=])([\w.]+)", token)
        if not match:
            raise ValueError("Invalid test filter")
        field, operation, prefix = match.groups()
        value = ({False, True} if field == "Name" or operation.endswith("=") else {True} if prefix in namespace
                 else {False, True} if namespace in prefix else {False})
        return {not item for item in value} if operation.startswith("!") else value

    def conjunction():
        nonlocal index
        value = atom()
        while index < len(tokens) and tokens[index] == "&":
            index += 1
            right = atom()
            value = {a and b for a in value for b in right}
        return value

    def expression_value():
        nonlocal index
        value = conjunction()
        while index < len(tokens) and tokens[index] == "|":
            index += 1
            right = conjunction()
            value = {a or b for a in value for b in right}
        return value

    try:
        result = expression_value()
        return True if index != len(tokens) else True in result
    except (ValueError, IndexError):
        return True


def complement(expression):
    """Negate a VSTest filter, preserving parentheses and AND/OR precedence."""
    def invert(node):
        if isinstance(node, ast.Constant) and isinstance(node.value, str):
            term = re.fullmatch(r"(Name|FullyQualifiedName)(!?[~=])([\w.]+)", node.value)
            if term:
                field, op, value = term.groups()
                return field + (op[1:] if op.startswith("!") else "!" + op) + value
        if isinstance(node, ast.BinOp) and isinstance(node.op, (ast.BitAnd, ast.BitOr)):
            join = " | " if isinstance(node.op, ast.BitAnd) else " & "
            return "(" + invert(node.left) + join + invert(node.right) + ")"
        raise ValueError(f"Unsupported VSTest filter: {expression}")

    quoted = re.sub(r"(?:FullyQualifiedName|Name)!?[~=][\w.]+", lambda m: repr(m[0]), expression)
    return invert(ast.parse(quoted, mode="eval").body)
