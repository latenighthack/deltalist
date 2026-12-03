#pragma once
// Private helpers shared by the models: dl_value -> QVariant. Not installed; include as "Values.h" from src/.

#include <QString>
#include <QVariant>
#include <deltalist.h>

namespace deltalist::detail {

// Converts an owned dl_value to a QVariant and frees it (dl_value_free) on every path.
// DL_NULL, DL_BYTES and DL_HANDLE become an invalid QVariant (handles are released by the free).
inline QVariant takeValue(dl_value &v)
{
    QVariant result;
    switch (v.kind) {
    case DL_BOOL: result = QVariant(v.b); break;
    case DL_INT: result = QVariant(static_cast<qint64>(v.i)); break;
    case DL_DOUBLE: result = QVariant(v.d); break;
    case DL_STRING:
        result = QVariant(QString::fromUtf8(reinterpret_cast<const char *>(v.bytes.ptr),
                                            static_cast<qsizetype>(v.bytes.len)));
        break;
    default: break;
    }
    dl_value_free(&v);
    return result;
}

// Reads one key through an out-parameter call: `readInto(&out)`.
template<typename Fn>
inline QVariant readValue(Fn &&readInto)
{
    dl_value v{};
    v.kind = DL_NULL;
    readInto(&v);
    return takeValue(v);
}

// A string that is equal for equal keys and distinguishes int keys from string keys (for hashing).
inline QString keyToken(const QVariant &key)
{
    switch (key.typeId()) {
    case QMetaType::LongLong:
    case QMetaType::Int: return QLatin1Char('i') + QString::number(key.toLongLong());
    case QMetaType::QString: return QLatin1Char('s') + key.toString();
    default: return QString();
    }
}

} // namespace deltalist::detail
