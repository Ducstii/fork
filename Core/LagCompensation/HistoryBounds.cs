using System.Collections.Generic;
using UnityEngine;

namespace Mirror
{
    public class HistoryBounds
    {
        readonly int boundsPerBucket;
        readonly Queue<MinMaxBounds> fullBuckets;

        readonly int bucketLimit;

        MinMaxBounds? currentBucket;
        int currentBucketSize;

        public int boundsCount { get; private set; }

        MinMaxBounds totalMinMax;
        public Bounds total
        {
            get
            {
                Bounds bounds = new Bounds();
                bounds.SetMinMax(totalMinMax.min, totalMinMax.max);
                return bounds;
            }
        }

        public HistoryBounds(int boundsLimit, int boundsPerBucket)
        {
            this.boundsPerBucket = boundsPerBucket;
            this.bucketLimit = (boundsLimit / boundsPerBucket);

            fullBuckets = new Queue<MinMaxBounds>(bucketLimit + 1);
        }

        public void Insert(Bounds bounds)
        {
            MinMaxBounds minmax = new MinMaxBounds
            {
                min = bounds.min,
                max = bounds.max
            };

            if (boundsCount == 0)
            {
                totalMinMax = minmax;
            }

            if (currentBucket == null)
            {
                currentBucket = minmax;
            }
            else
            {
                currentBucket.Value.Encapsulate(minmax);
            }

            currentBucketSize += 1;
            boundsCount += 1;

            totalMinMax.Encapsulate(minmax);

            if (currentBucketSize == boundsPerBucket)
            {
                fullBuckets.Enqueue(currentBucket.Value);
                currentBucket = null;
                currentBucketSize = 0;

                if (fullBuckets.Count > bucketLimit)
                {
                    fullBuckets.Dequeue();
                    boundsCount -= boundsPerBucket;

                    totalMinMax = minmax;
                    foreach (MinMaxBounds bucket in fullBuckets)
                        totalMinMax.Encapsulate(bucket);
                }
            }
        }

        public void Reset()
        {
            fullBuckets.Clear();
            currentBucket = null;
            currentBucketSize = 0;
            boundsCount = 0;
            totalMinMax = new MinMaxBounds();
        }
    }
}
