using MoonSharp.Interpreter.Debugging;

namespace MoonSharp.Interpreter.Execution.VM
{
	internal class Instruction
	{
		internal OpCode OpCode;
		internal SymbolRef Symbol;
		internal SymbolRef[] SymbolList;
		internal string Name;
		internal DynValue Value;
		internal int NumVal;
		internal int NumVal2;
		internal SourceRef SourceCodeRef;

		internal Instruction(SourceRef sourceref)
		{
			SourceCodeRef = sourceref;
		}


	}
}
