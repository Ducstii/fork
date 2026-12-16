using System;

namespace Mirror;

public struct ExponentialMovingAverage(int n)
{
	private readonly double alpha = 2.0 / (double)(n + 1);

	private bool initialized = false;

	public double Value = 0.0;

	public double Variance = 0.0;

	public double StandardDeviation = 0.0;

	public void Add(double newValue)
	{
		if (initialized)
		{
			double num = newValue - Value;
			Value += alpha * num;
			Variance = (1.0 - alpha) * (Variance + alpha * num * num);
			StandardDeviation = Math.Sqrt(Variance);
		}
		else
		{
			Value = newValue;
			initialized = true;
		}
	}

	public void Reset()
	{
		initialized = false;
		Value = 0.0;
		Variance = 0.0;
		StandardDeviation = 0.0;
	}
}
