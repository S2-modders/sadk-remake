using System;

namespace MoonSharp.Interpreter.Execution.VM
{
	sealed partial class Processor
	{
		private void ClearBlockData(Instruction I)
		{
			int from = I.NumVal;
			int to = I.NumVal2;

			if (to >= 0 && from >= 0 && to >= from)
			{
				this.m_ExecutionStack.Peek().ClearLocals(from, to);
			}
		}




	}
}
