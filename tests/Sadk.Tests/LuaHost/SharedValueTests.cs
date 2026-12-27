using Sadk.Engine.Lua;
using Xunit.Abstractions;

namespace Sadk.Tests.LuaHost;

/// <summary>
/// The interpreter shares its values and uses its call frames again (src/Sadk.Lua/FORK.md 8): what a script sees stays Lua's.
/// A captured variable is one variable for all who captured it, a copied value stays what it was, a frame shows nothing of the
/// call that had it before, and a script's tick allocates little.
/// </summary>
public sealed class SharedValueTests(ITestOutputHelper output)
{
    [LuaLibrary("t")]
    sealed class KeepingLibrary : LuaLibrary
    {
        public readonly List<LuaArgs> Kept = new();

        [LuaFunction("keep")]
        public LuaResult Keep(LuaArgs a)
        {
            Kept.Add(a);
            return LuaResult.Of(Kept.Count);
        }

        [LuaFunction("half")] public LuaResult Half(LuaArgs a) => LuaResult.Of(a.Float(0) / 2);
        [LuaFunction("isBig")] public LuaResult IsBig(LuaArgs a) => LuaResult.Of(a.Int(0) > 100);

        /// <summary>
        /// Reads its second argument after a call back into Lua that itself calls bindings.
        /// </summary>
        [LuaFunction("callFirst")]
        public LuaResult CallFirst(LuaArgs a)
        {
            State.Call(a.String(0), 7, 8, 9);
            return LuaResult.Of(a.Int(1));
        }
    }

    static (LuaTestState S, KeepingLibrary Lib) Make()
    {
        var lib = new KeepingLibrary();
        var libraries = new LuaLibraries();
        libraries.Add(LuaContext.Match, new LuaLibraryEntry("t", "engine", st => st.Install(lib)));
        return (new LuaTestState(libraries: libraries), lib);
    }

    [Theory]
    // two closures over one variable, and the function that declares it
    [InlineData("local n = 0; local function inc() n = n + 1 end; local function get() return n end; inc(); n = n + 10; inc(); return get() .. ' ' .. n", "12 12")]
    // a variable captured before it has a value
    [InlineData("local x; local f = function() return x end; x = 5; return tostring(f())", "5")]
    [InlineData("local function fact(n) if n <= 1 then return 1 end return n * fact(n - 1) end; return tostring(fact(10))", "3628800")]
    // every run of a block has variables of its own
    [InlineData("local fs = {}; for i = 1, 3 do local x = i * 10; fs[i] = function() x = x + 1; return x end end; return fs[1]() .. ' ' .. fs[1]() .. ' ' .. fs[2]() .. ' ' .. fs[3]()", "11 12 21 31")]
    [InlineData("local fs = {}; for i = 1, 3 do fs[i] = function() i = i + 1; return i end end; return fs[1]() .. ' ' .. fs[1]() .. ' ' .. fs[2]()", "2 3 3")]
    [InlineData("local fs, i = {}, 0; while true do local x = i; i = i + 1; fs[i] = function() return x end; if i == 3 then break end end; return fs[1]() .. fs[2]() .. fs[3]()", "012")]
    // a parameter, and a variable captured through a function between
    [InlineData("local function f(p) local g = function() local h = function() p = p + 1 end; h(); return p end; return g() + p end; return tostring(f(1))", "4")]
    // the same function again: not the last call's variables
    [InlineData("local function make() local n = 0; return function() n = n + 1; return n end end; local a, b = make(), make(); a(); a(); return a() .. ' ' .. b()", "3 1")]
    public void ACapturedVariableIsOneVariable(string code, string expected)
    {
        using var s = new LuaTestState();
        Assert.Equal(expected, s.Eval(code));
    }

    [Theory]
    [InlineData("local a = 1; local b = a; a = a + 1; return b .. ' ' .. a", "1 2")]
    [InlineData("local n = 5; local t = {x = n}; n = n + 1; t.y = n; n = n + 1; return t.x .. ' ' .. t.y", "5 6")]
    // the loop counter is counted on, what was taken from it stays; below and above the shared integers
    [InlineData("local t = {}; for i = 1, 3 do t[i] = i end; return t[1] .. ' ' .. t[2] .. ' ' .. t[3]", "1 2 3")]
    [InlineData("local t = {}; for i = 1022, 1025 do t[i] = i end; return t[1022] .. ' ' .. t[1023] .. ' ' .. t[1024] .. ' ' .. t[1025]", "1022 1023 1024 1025")]
    [InlineData("local t = {}; for i = -127, -130, -1 do t[-i] = i end; return t[127] .. ' ' .. t[128] .. ' ' .. t[129] .. ' ' .. t[130]", "-127 -128 -129 -130")]
    [InlineData("local t = {}; for i = 1, 2, 0.5 do t[i * 2] = i end; return t[2] .. ' ' .. t[3] .. ' ' .. t[4]", "1 1.5 2")]
    public void ACopiedValueStaysWhatItWas(string code, string expected)
    {
        using var s = new LuaTestState();
        Assert.Equal(expected, s.Eval(code));
    }

    [Fact]
    public void ANumberThatIsNoneEqualsNotEvenItself()
    {
        using var s = new LuaTestState();
        Assert.Equal("false true false", s.Eval("local x = 0 / 0; local t = {v = x}; return tostring(x == x) .. ' ' .. tostring(x ~= x) .. ' ' .. tostring(t.v == t.v)"));
    }

    [Fact]
    public void MinusZeroIsNotTheSharedZero()
    {
        using var s = new LuaTestState();
        Assert.Equal("true true true", s.Eval("local z, m = 0, -1; return tostring(1 / (z * m) < 0) .. ' ' .. tostring(1 / z > 0) .. ' ' .. tostring(z == z * m)"));
    }

    [Theory]
    [InlineData("local function g() return 1, 2, 3 end; local function f(a, b, c, d) return tostring(a) .. tostring(b) .. tostring(c) .. tostring(d) end; return f(g()) .. ' ' .. f((g())) .. ' ' .. f(9, g()) .. ' ' .. f(g(), 9)",
        "123nil 1nilnilnil 9123 19nilnil")]
    [InlineData("local function f(a, ...) local t = {...}; return tostring(a) .. ':' .. #t .. ':' .. tostring(t[1]) .. tostring(t[#t]) end; return f(1, 2, 3, 4) .. ' ' .. f(1) .. ' ' .. f(1, 'x')",
        "1:3:24 1:0:nilnil 1:1:xx")]
    [InlineData("local function pass(...) return ... end; local a, b = pass(pass(4, 5)); local c = pass(); return tostring(a) .. tostring(b) .. tostring(c)", "45nil")]
    [InlineData("local function nothing() end; local function count(...) return #{...} end; return count(nothing()) .. ' ' .. count(1, nothing())", "0 1")]
    // deep enough that the frames beyond the kept ones are made anew, twice
    [InlineData("local function sum(n) if n == 0 then return 0 end local mine = n; local rest = sum(n - 1); return mine + rest end; return sum(3000) .. ' ' .. sum(3000)", "4501500 4501500")]
    public void ArgumentsAndResultsReachTheirPlaces(string code, string expected)
    {
        using var s = new LuaTestState(numbers: MoonSharp.Interpreter.NumberModel.Double);
        Assert.Equal(expected, s.Eval(code));
    }

    /// <summary>
    /// The interpreter steps through <c>pairs</c> and <c>ipairs</c> itself, over one key and value it uses for every step.
    /// </summary>
    [Theory]
    [InlineData("local t = {10, 20, 30}; local r = ''; for i, v in ipairs(t) do for j, w in ipairs(t) do if j == i then r = r .. i .. v .. w .. ' ' end end end; return r", "11010 22020 33030 ")]
    [InlineData("local t = {a = 1, b = 2, 7}; local r = ''; for k, v in pairs(t) do for l, w in pairs(t) do if k == l then r = r .. k .. v .. w .. ' ' end end end; return r", "a11 b22 177 ")]
    [InlineData("local t, copy = {a = 1, b = 'x', c = false}, {}; for k, v in pairs(t) do copy[k] = v end; return copy.a .. copy.b .. tostring(copy.c)", "1xfalse")]
    [InlineData("local fs = {}; for i, v in ipairs({5, 6}) do fs[i] = function() v = v + i; return v end end; return fs[1]() .. fs[1]() .. fs[2]()", "678")]
    // one variable, and more than the step gives
    [InlineData("local r = ''; for k in pairs({x = 1, y = 2}) do r = r .. k end; for i, v, w in ipairs({4}) do r = r .. i .. v .. tostring(w) end; return r", "xy14nil")]
    // cleared while it is walked, a hole, nothing
    [InlineData("local t = {a = 1, b = 2, c = 3}; local r = ''; for k in pairs(t) do t[k] = nil; r = r .. k end; for k in pairs(t) do r = r .. '!' end; return r", "abc")]
    [InlineData("local n = 0; for i in ipairs({1, 2, nil, 4}) do n = n + 1 end; for k in pairs({}) do n = n + 10 end; for i in ipairs({}) do n = n + 100 end; return tostring(n)", "2")]
    // functions of the script's own in their place
    [InlineData("local own = ipairs; ipairs = function(t) return function(s, i) i = i + 1; if s[i] then return i, s[i] * 2 end end, t, 0 end; local r = ''; for i, v in ipairs({1, 2}) do r = r .. v end; for i, v in own({1, 2}) do r = r .. v end; return r", "2412")]
    [InlineData("local t = setmetatable({}, {__pairs = function() return function(_, k) if not k then return 'only', 1 end end, nil, nil end}); local r = ''; for k, v in pairs(t) do r = r .. k .. v end; return r", "only1")]
    public void ALoopGoesOverATableAsLuas(string code, string expected)
    {
        using var s = new LuaTestState();
        Assert.Equal(expected, s.Eval(code));
    }

    [Fact]
    public void ALoopWhoseKeyIsGoneIsAnErrorAtTheLoop()
    {
        using var s = new LuaTestState();
        // the cleared key is collected when a new one comes, and the walk cannot go on from it
        var r = s.Run("local t = {a = 1, b = 2}\nfor k in pairs(t) do\n  t.a = nil; t.new = 1\nend", "walk.lua");
        Assert.False(r.Ok);
        Assert.StartsWith("walk.lua:2: ", r.Error);
        Assert.Contains("invalid key to 'next'", r.Error);
        Assert.False(s.Run("for k in ipairs(nil) do end").Ok);
    }

    [Fact]
    public void AnErrorLeavesTheFramesUsable()
    {
        using var s = new LuaTestState();
        Assert.Equal("false false 6 3", s.Eval("""
            local function bad(n) local keep = {n}; if n == 0 then error('deep') end; bad(n - 1); return keep end
            local function good(a, b) local sum = a + b; return sum end
            local first = pcall(bad, 5)
            local second = pcall(function() return good(1, nil) end)
            local ok, six = pcall(good, 2, 4)
            return tostring(first) .. ' ' .. tostring(second) .. ' ' .. six .. ' ' .. good(1, 2)
            """));
        // an error that ends the whole call: the next one starts on clean frames
        Assert.False(s.Run("local function f(n) if n == 0 then local x = nil; return x.y end return f(n - 1) + 1 end; return f(20)").Ok);
        Assert.Equal(20.0, s.Eval("local function f(n) if n == 0 then return 0 end return f(n - 1) + 1 end; return f(20)"));
    }

    [Fact]
    public void CoroutinesKeepTheirOwnFrames()
    {
        using var s = new LuaTestState();
        Assert.Equal("1:a 10:b 3:a 30:b", s.Eval("""
            local function run(name, step)
                local sum = 0
                local function add(n) local before = sum; sum = before + n; coroutine.yield(sum .. ':' .. name) end
                add(step); add(2 * step)
            end
            local a, b = coroutine.wrap(run), coroutine.wrap(run)
            return a('a', 1) .. ' ' .. b('b', 10) .. ' ' .. a() .. ' ' .. b()
            """));
    }

    [Fact]
    public void ACallbackReadsItsArgumentsAfterACallBackIntoLua()
    {
        var (s, _) = Make();
        using var _s = s;
        Assert.Equal(55.0, s.Eval("function back(a, b, c) for i = 1, 5 do t.half(a + i) end; return t.isBig(b) end; return t.callFirst('back', 55)"));
        // print turns each argument into text with Lua's own functions before it reads the next
        s.Eval("local m = setmetatable({}, {__tostring = function() return tostring(1) .. tostring(2) end}); print(m, 'after', m)");
        Assert.Contains(s.Log, l => l.EndsWith(": 12\tafter\t12", StringComparison.Ordinal));
    }

    [Fact]
    public void ABindingMayKeepItsArguments()
    {
        var (s, lib) = Make();
        using var _s = s;
        Assert.Equal("1 2 3", s.Eval("local x = 1.5; local a = t.keep(x, 'text', {5}, nil, true); x = 99; return a .. ' ' .. t.keep(77) .. ' ' .. t.keep()"));
        var first = lib.Kept[0];
        Assert.Equal(5, first.Count);
        Assert.Equal((1.5, "text", 5.0, null, true), (first.Raw(0), first.Raw(1), first.Table(2)!.Get(1.0), first.Raw(3), first.Raw(4)));
        Assert.Equal((1, 1.5f, true, false, true), (first.Int(0), first.Float(0), first.Bool(0), first.Bool(3), first.IsNil(9)));
        Assert.Equal(77, lib.Kept[1].Int(0));
        Assert.Equal(0, lib.Kept[2].Count);
    }

    [Fact]
    public void AResultGivesItsValues()
    {
        Assert.Empty(LuaResult.None.Values);
        Assert.Equal(new object?[] { 3.0 }, LuaResult.Of(3).Values);
        Assert.Equal(new object?[] { 0.5 }, LuaResult.Of(0.5f).Values);
        Assert.Equal(new object?[] { true }, LuaResult.Of(true).Values);
        Assert.Equal(new object?[] { null }, LuaResult.Of(null).Values);
        Assert.Equal(new object?[] { 3.0, "x", 0.5 }, LuaResult.Many(3, "x", 0.5f).Values);
    }

    /// <summary>
    /// The work of a mission's tick: calls, bindings, globals, comparisons, a loop over a list. What it allocates is counted
    /// on the calling thread, after the frames of its depth were made. The interpreter that copied every value it read took 12 KB for it.
    /// </summary>
    [Fact]
    public void ATickOfAScriptAllocatesLittle()
    {
        var (s, _) = Make();
        using var _s = s;
        s.Eval("""
            state = {done = false, limit = 100}
            list = {3, 4, 5}
            function check(n) return not state.done and n < state.limit end
            function onTick(tick)
                local found = 0
                for i, v in ipairs(list) do
                    if check(v) and not t.isBig(v) then found = found + 1 end
                end
                for i = 1, 5 do
                    if t.half(i) == 2 and found == 3 then found = 0 end
                end
                state.found = found
            end
            """);
        for (int i = 0; i < 50; i++) Assert.True(s.State.Call("onTick", i).Ok);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) s.State.Call("onTick", i);
        long perTick = (GC.GetAllocatedBytesForCurrentThread() - before) / 1000;
        output.WriteLine($"{perTick} bytes a tick");
        Assert.True(perTick < 1200, $"{perTick} bytes a tick");
        Assert.Equal(0.0, s.Eval("return state.found"));
    }
}
