package com.latenighthack.deltalist.nativeabi

import com.latenighthack.deltalist.Change
import com.latenighthack.deltalist.Mutation

/** One host-visible step of a delta, in running coordinates. Moves are always single-item. */
internal sealed class Step {
    class Insert(val index: Int, val count: Int, val tokens: LongArray) : Step()
    class Remove(val index: Int, val count: Int) : Step()
    class Move(val from: Int, val to: Int) : Step()
    class Update(val index: Int, val count: Int) : Step()
}

/**
 * The host's view of one flat list: which item sits at each position, as the host has applied the callbacks so far.
 *
 * Every position holds a session-unique token (an item identity: it follows the item through moves and is fresh for
 * an inserted item and for every item after a reload). The tokens are also the synthesized stable keys of items
 * that carry no key of their own.
 *
 * Outside a delta the positions are the current snapshot's. During a delta ([begin] .. [finish]) [running] holds the
 * list as it is after the steps applied so far, and each token resolves to where the item is in a snapshot:
 * the NEW snapshot at its final index (survivors, inserted items), or the OLD snapshot at its old index (an item this
 * delta removes, which the host still shows until the `remove` callback). This is "map each running index to the new
 * snapshot by identity": it equals mapping by key whenever keys are unique, and it does not need a key for every
 * row (which could force lazily mapped or unloaded rows).
 *
 * Pure Kotlin, no cinterop: the sectioned view can reuse it per section.
 */
internal class RunningCoordinates {
    private var tokens = ArrayList<Long>()
    private var nextToken = 0L
    private var running: ArrayList<Long>? = null
    private val resolved = HashMap<Long, Int>()

    /** True once a first snapshot has been delivered, so mutations have something to apply to. */
    var hasBaseline: Boolean = false
        private set

    val inDelta: Boolean get() = running != null

    val size: Int get() = (running ?: tokens).size

    /** The token at [index] of the host's current list, or null when out of range. */
    fun tokenAt(index: Long): Long? {
        val list = running ?: tokens
        return if (index < 0 || index >= list.size) null else list[index.toInt()]
    }

    /**
     * Where the item at [index] lives: >= 0 is an index in the new (current) snapshot, < 0 is `-(oldIndex) - 1` in
     * the previous snapshot. Null when out of range.
     */
    fun refAt(index: Long): Int? {
        val token = tokenAt(index) ?: return null
        return if (running == null) index.toInt() else resolved[token] ?: index.toInt()
    }

    /** The host's list becomes [size] fresh items. */
    fun reload(size: Int) {
        tokens = ArrayList<Long>(size).also { for (i in 0 until size) it.add(nextToken++) }
        running = null
        resolved.clear()
        hasBaseline = true
    }

    /**
     * Validates [change] against the host's current list and plans its steps, or returns null when it does not fit
     * (no baseline, a range outside the list, or a final size other than [newSize]): the caller delivers a reload.
     * Plans nothing on failure that must be undone; nothing is applied until [begin].
     */
    fun plan(change: Change, newSize: Int): List<Step>? {
        val mutations = (change as? Change.Mutations)?.operations ?: return null
        if (!hasBaseline) return null
        val sim = ArrayList(tokens)
        val steps = ArrayList<Step>()
        val insertedAt = HashMap<Long, Int>()
        val removedOld = ArrayList<Long>()
        for (op in mutations) {
            when (op) {
                is Mutation.Insert -> {
                    if (op.count < 0 || op.index < 0 || op.index > sim.size) return null
                    if (op.count == 0) continue
                    val ids = LongArray(op.count) { nextToken++ }
                    for (k in 0 until op.count) {
                        sim.add(op.index + k, ids[k])
                        insertedAt[ids[k]] = op.index + k
                    }
                    steps.add(Step.Insert(op.index, op.count, ids))
                }
                is Mutation.Remove -> {
                    if (op.count < 0 || op.index < 0 || op.index + op.count > sim.size) return null
                    if (op.count == 0) continue
                    repeat(op.count) { removedOld.add(sim.removeAt(op.index)) }
                    steps.add(Step.Remove(op.index, op.count))
                }
                is Mutation.Update -> {
                    if (op.count < 0 || op.index < 0 || op.index + op.count > sim.size) return null
                    if (op.count == 0) continue
                    steps.add(Step.Update(op.index, op.count))
                }
                is Mutation.Move -> {
                    if (op.count < 0) return null
                    // A Move with count > 1 is `count` single moves, exactly as applyChange applies it.
                    for (k in 0 until op.count) {
                        val from = op.fromIndex + k
                        val to = op.toIndex + k
                        if (from < 0 || from >= sim.size) return null
                        val token = sim.removeAt(from)
                        if (to < 0 || to > sim.size) return null
                        sim.add(to, token)
                        steps.add(Step.Move(from, to))
                    }
                }
            }
        }
        if (sim.size != newSize) return null

        resolved.clear()
        for (i in sim.indices) resolved[sim[i]] = i
        if (removedOld.isNotEmpty()) {
            val oldIndex = HashMap<Long, Int>()
            for (i in tokens.indices) oldIndex[tokens[i]] = i
            for (token in removedOld) {
                val old = oldIndex[token]
                // An item inserted and removed within the delta exists in neither snapshot at a stable place; it
                // keeps the index it was inserted at in the new snapshot.
                resolved[token] = if (old != null) -old - 1 else insertedAt[token] ?: 0
            }
        }
        running = ArrayList(tokens)
        return steps
    }

    /** Applies [step] to the host's list. Call before delivering the step's callback, so reads inside it see the result. */
    fun apply(step: Step) {
        val list = running ?: error("apply outside a delta")
        when (step) {
            is Step.Insert -> for (k in 0 until step.count) list.add(step.index + k, step.tokens[k])
            is Step.Remove -> repeat(step.count) { list.removeAt(step.index) }
            is Step.Move -> list.add(step.to, list.removeAt(step.from))
            is Step.Update -> {}
        }
    }

    /** The delta is complete: the running list is the current snapshot's. */
    fun finish() {
        val list = running ?: return
        tokens = list
        running = null
        resolved.clear()
    }

    /** Abandons a delta (the view failed or was released mid-delta). */
    fun abandon() {
        running = null
        resolved.clear()
    }
}
