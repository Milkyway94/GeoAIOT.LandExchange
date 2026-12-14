// Code generated - DO NOT EDIT.
// This file is a generated binding and any manual changes will be lost.

package anchorregistry

import (
	"context"
	"errors"
	"math/big"
	"strings"
	"time"

	ethereum "github.com/ethereum/go-ethereum"
	"github.com/ethereum/go-ethereum/accounts/abi"
	"github.com/ethereum/go-ethereum/accounts/abi/bind"
	"github.com/ethereum/go-ethereum/common"
	"github.com/ethereum/go-ethereum/core/types"
	"github.com/ethereum/go-ethereum/event"
)

// Reference imports to suppress errors if they are not otherwise used.
var (
	_ = errors.New
	_ = big.NewInt
	_ = strings.NewReader
	_ = ethereum.NotFound
	_ = bind.Bind
	_ = common.Big1
	_ = types.BloomLookup
	_ = event.NewSubscription
	_ = abi.ConvertType
	_ = time.Tick
	_ = context.Background
)

// AnchorRegistryAnchor is an auto generated low-level Go binding around an user-defined struct.
type AnchorRegistryAnchor struct {
	MerkleRoot  [32]byte
	Seq         uint64
	AnchoredAt  uint64
	BlockNumber uint64
	EventCount  uint32
	Submitter   common.Address
}

// AnchorRegistryMetaData contains all meta data concerning the AnchorRegistry contract.
var AnchorRegistryMetaData = &bind.MetaData{
	ABI: "[{\"type\":\"constructor\",\"inputs\":[{\"name\":\"initialAdmin\",\"type\":\"address\",\"internalType\":\"address\"},{\"name\":\"initialWriter\",\"type\":\"address\",\"internalType\":\"address\"}],\"stateMutability\":\"nonpayable\"},{\"type\":\"function\",\"name\":\"MERKLE_FORMAT_VERSION\",\"inputs\":[],\"outputs\":[{\"name\":\"\",\"type\":\"uint16\",\"internalType\":\"uint16\"}],\"stateMutability\":\"view\"},{\"type\":\"function\",\"name\":\"acceptAdmin\",\"inputs\":[],\"outputs\":[],\"stateMutability\":\"nonpayable\"},{\"type\":\"function\",\"name\":\"addWriter\",\"inputs\":[{\"name\":\"writer\",\"type\":\"address\",\"internalType\":\"address\"}],\"outputs\":[],\"stateMutability\":\"nonpayable\"},{\"type\":\"function\",\"name\":\"admin\",\"inputs\":[],\"outputs\":[{\"name\":\"\",\"type\":\"address\",\"internalType\":\"address\"}],\"stateMutability\":\"view\"},{\"type\":\"function\",\"name\":\"anchor\",\"inputs\":[{\"name\":\"anchorGroupId\",\"type\":\"bytes16\",\"internalType\":\"bytes16\"},{\"name\":\"merkleRoot\",\"type\":\"bytes32\",\"internalType\":\"bytes32\"},{\"name\":\"eventCount\",\"type\":\"uint32\",\"internalType\":\"uint32\"}],\"outputs\":[{\"name\":\"seq\",\"type\":\"uint64\",\"internalType\":\"uint64\"}],\"stateMutability\":\"nonpayable\"},{\"type\":\"function\",\"name\":\"anchorCount\",\"inputs\":[],\"outputs\":[{\"name\":\"\",\"type\":\"uint64\",\"internalType\":\"uint64\"}],\"stateMutability\":\"view\"},{\"type\":\"function\",\"name\":\"anchorGroupIdAt\",\"inputs\":[{\"name\":\"seq\",\"type\":\"uint64\",\"internalType\":\"uint64\"}],\"outputs\":[{\"name\":\"\",\"type\":\"bytes16\",\"internalType\":\"bytes16\"}],\"stateMutability\":\"view\"},{\"type\":\"function\",\"name\":\"anchorGroupIdOf\",\"inputs\":[{\"name\":\"merkleRoot\",\"type\":\"bytes32\",\"internalType\":\"bytes32\"}],\"outputs\":[{\"name\":\"\",\"type\":\"bytes16\",\"internalType\":\"bytes16\"}],\"stateMutability\":\"view\"},{\"type\":\"function\",\"name\":\"getAnchor\",\"inputs\":[{\"name\":\"anchorGroupId\",\"type\":\"bytes16\",\"internalType\":\"bytes16\"}],\"outputs\":[{\"name\":\"a\",\"type\":\"tuple\",\"internalType\":\"structAnchorRegistry.Anchor\",\"components\":[{\"name\":\"merkleRoot\",\"type\":\"bytes32\",\"internalType\":\"bytes32\"},{\"name\":\"seq\",\"type\":\"uint64\",\"internalType\":\"uint64\"},{\"name\":\"anchoredAt\",\"type\":\"uint64\",\"internalType\":\"uint64\"},{\"name\":\"blockNumber\",\"type\":\"uint64\",\"internalType\":\"uint64\"},{\"name\":\"eventCount\",\"type\":\"uint32\",\"internalType\":\"uint32\"},{\"name\":\"submitter\",\"type\":\"address\",\"internalType\":\"address\"}]}],\"stateMutability\":\"view\"},{\"type\":\"function\",\"name\":\"isAnchored\",\"inputs\":[{\"name\":\"anchorGroupId\",\"type\":\"bytes16\",\"internalType\":\"bytes16\"}],\"outputs\":[{\"name\":\"\",\"type\":\"bool\",\"internalType\":\"bool\"}],\"stateMutability\":\"view\"},{\"type\":\"function\",\"name\":\"isWriter\",\"inputs\":[{\"name\":\"\",\"type\":\"address\",\"internalType\":\"address\"}],\"outputs\":[{\"name\":\"\",\"type\":\"bool\",\"internalType\":\"bool\"}],\"stateMutability\":\"view\"},{\"type\":\"function\",\"name\":\"pendingAdmin\",\"inputs\":[],\"outputs\":[{\"name\":\"\",\"type\":\"address\",\"internalType\":\"address\"}],\"stateMutability\":\"view\"},{\"type\":\"function\",\"name\":\"removeWriter\",\"inputs\":[{\"name\":\"writer\",\"type\":\"address\",\"internalType\":\"address\"}],\"outputs\":[],\"stateMutability\":\"nonpayable\"},{\"type\":\"function\",\"name\":\"transferAdmin\",\"inputs\":[{\"name\":\"newAdmin\",\"type\":\"address\",\"internalType\":\"address\"}],\"outputs\":[],\"stateMutability\":\"nonpayable\"},{\"type\":\"function\",\"name\":\"verifyInclusion\",\"inputs\":[{\"name\":\"anchorGroupId\",\"type\":\"bytes16\",\"internalType\":\"bytes16\"},{\"name\":\"leaf\",\"type\":\"bytes32\",\"internalType\":\"bytes32\"},{\"name\":\"leafIndex\",\"type\":\"uint256\",\"internalType\":\"uint256\"},{\"name\":\"proof\",\"type\":\"bytes32[]\",\"internalType\":\"bytes32[]\"}],\"outputs\":[{\"name\":\"\",\"type\":\"bool\",\"internalType\":\"bool\"}],\"stateMutability\":\"view\"},{\"type\":\"function\",\"name\":\"verifyProof\",\"inputs\":[{\"name\":\"leaf\",\"type\":\"bytes32\",\"internalType\":\"bytes32\"},{\"name\":\"leafIndex\",\"type\":\"uint256\",\"internalType\":\"uint256\"},{\"name\":\"treeSize\",\"type\":\"uint256\",\"internalType\":\"uint256\"},{\"name\":\"proof\",\"type\":\"bytes32[]\",\"internalType\":\"bytes32[]\"},{\"name\":\"root\",\"type\":\"bytes32\",\"internalType\":\"bytes32\"}],\"outputs\":[{\"name\":\"\",\"type\":\"bool\",\"internalType\":\"bool\"}],\"stateMutability\":\"pure\"},{\"type\":\"function\",\"name\":\"writerCount\",\"inputs\":[],\"outputs\":[{\"name\":\"\",\"type\":\"uint256\",\"internalType\":\"uint256\"}],\"stateMutability\":\"view\"},{\"type\":\"event\",\"name\":\"AdminTransferStarted\",\"inputs\":[{\"name\":\"currentAdmin\",\"type\":\"address\",\"indexed\":true,\"internalType\":\"address\"},{\"name\":\"pendingAdmin\",\"type\":\"address\",\"indexed\":true,\"internalType\":\"address\"}],\"anonymous\":false},{\"type\":\"event\",\"name\":\"AdminTransferred\",\"inputs\":[{\"name\":\"previousAdmin\",\"type\":\"address\",\"indexed\":true,\"internalType\":\"address\"},{\"name\":\"newAdmin\",\"type\":\"address\",\"indexed\":true,\"internalType\":\"address\"}],\"anonymous\":false},{\"type\":\"event\",\"name\":\"AnchorRecorded\",\"inputs\":[{\"name\":\"anchorGroupId\",\"type\":\"bytes16\",\"indexed\":true,\"internalType\":\"bytes16\"},{\"name\":\"merkleRoot\",\"type\":\"bytes32\",\"indexed\":true,\"internalType\":\"bytes32\"},{\"name\":\"seq\",\"type\":\"uint64\",\"indexed\":true,\"internalType\":\"uint64\"},{\"name\":\"eventCount\",\"type\":\"uint32\",\"indexed\":false,\"internalType\":\"uint32\"},{\"name\":\"anchoredAt\",\"type\":\"uint64\",\"indexed\":false,\"internalType\":\"uint64\"},{\"name\":\"submitter\",\"type\":\"address\",\"indexed\":false,\"internalType\":\"address\"}],\"anonymous\":false},{\"type\":\"event\",\"name\":\"WriterAdded\",\"inputs\":[{\"name\":\"writer\",\"type\":\"address\",\"indexed\":true,\"internalType\":\"address\"},{\"name\":\"by\",\"type\":\"address\",\"indexed\":true,\"internalType\":\"address\"}],\"anonymous\":false},{\"type\":\"event\",\"name\":\"WriterRemoved\",\"inputs\":[{\"name\":\"writer\",\"type\":\"address\",\"indexed\":true,\"internalType\":\"address\"},{\"name\":\"by\",\"type\":\"address\",\"indexed\":true,\"internalType\":\"address\"}],\"anonymous\":false},{\"type\":\"error\",\"name\":\"AnchorAlreadyRecorded\",\"inputs\":[{\"name\":\"anchorGroupId\",\"type\":\"bytes16\",\"internalType\":\"bytes16\"}]},{\"type\":\"error\",\"name\":\"AnchorConflict\",\"inputs\":[{\"name\":\"anchorGroupId\",\"type\":\"bytes16\",\"internalType\":\"bytes16\"},{\"name\":\"storedRoot\",\"type\":\"bytes32\",\"internalType\":\"bytes32\"},{\"name\":\"submittedRoot\",\"type\":\"bytes32\",\"internalType\":\"bytes32\"}]},{\"type\":\"error\",\"name\":\"AnchorNotFound\",\"inputs\":[{\"name\":\"anchorGroupId\",\"type\":\"bytes16\",\"internalType\":\"bytes16\"}]},{\"type\":\"error\",\"name\":\"InvalidAnchorGroupId\",\"inputs\":[]},{\"type\":\"error\",\"name\":\"InvalidEventCount\",\"inputs\":[]},{\"type\":\"error\",\"name\":\"InvalidMerkleRoot\",\"inputs\":[]},{\"type\":\"error\",\"name\":\"LastWriterCannotBeRemoved\",\"inputs\":[{\"name\":\"writer\",\"type\":\"address\",\"internalType\":\"address\"}]},{\"type\":\"error\",\"name\":\"MerkleRootAlreadyAnchored\",\"inputs\":[{\"name\":\"merkleRoot\",\"type\":\"bytes32\",\"internalType\":\"bytes32\"},{\"name\":\"existingAnchorGroupId\",\"type\":\"bytes16\",\"internalType\":\"bytes16\"}]},{\"type\":\"error\",\"name\":\"NotAdmin\",\"inputs\":[{\"name\":\"caller\",\"type\":\"address\",\"internalType\":\"address\"}]},{\"type\":\"error\",\"name\":\"NotPendingAdmin\",\"inputs\":[{\"name\":\"caller\",\"type\":\"address\",\"internalType\":\"address\"}]},{\"type\":\"error\",\"name\":\"NotWriter\",\"inputs\":[{\"name\":\"caller\",\"type\":\"address\",\"internalType\":\"address\"}]},{\"type\":\"error\",\"name\":\"SeqOutOfRange\",\"inputs\":[{\"name\":\"seq\",\"type\":\"uint64\",\"internalType\":\"uint64\"}]},{\"type\":\"error\",\"name\":\"WriterAlreadyAdded\",\"inputs\":[{\"name\":\"writer\",\"type\":\"address\",\"internalType\":\"address\"}]},{\"type\":\"error\",\"name\":\"WriterNotFound\",\"inputs\":[{\"name\":\"writer\",\"type\":\"address\",\"internalType\":\"address\"}]},{\"type\":\"error\",\"name\":\"ZeroAddress\",\"inputs\":[]}]",
	Bin: "0x608060405234801561001057600080fd5b5060405161131238038061131283398101604081905261002f916101ca565b6001600160a01b038216158061004c57506001600160a01b038116155b1561006a5760405163d92e233d60e01b815260040160405180910390fd5b600080546001600160a01b0319166001600160a01b03841690811782556040519091907ff8ccb027dfcd135e000e9d45e6cc2d662578a8825d4c45b5e32e0adf67e79ec6908290a36100bc81836100c3565b5050610224565b6001600160a01b0382166100ea5760405163d92e233d60e01b815260040160405180910390fd5b6001600160a01b03821660009081526003602052604090205460ff1615610133576040516325019ddb60e21b81526001600160a01b038316600482015260240160405180910390fd5b6001600160a01b0382166000908152600360205260408120805460ff19166001908117909155600280549192909161016c9084906101fd565b90915550506040516001600160a01b0380831691908416907fd70794aee7ce40a1d5b28381c62e215884808f1b1af74ca65ec351ceb3cc8f3990600090a35050565b80516001600160a01b03811681146101c557600080fd5b919050565b600080604083850312156101dd57600080fd5b6101e6836101ae565b91506101f4602084016101ae565b90509250929050565b8082018082111561021e57634e487b7160e01b600052601160045260246000fd5b92915050565b6110df806102336000396000f3fe608060405234801561001057600080fd5b506004361061010b5760003560e01c80635f6be1d9116100a2578063c46d034b11610071578063c46d034b14610303578063cceb300814610316578063da2824a814610329578063f851a4401461033c578063fc286c331461034f57600080fd5b80635f6be1d91461022557806375829def14610251578063a1b01c3614610264578063aa01e7ee1461027b57600080fd5b80632b29ba23116100de5780632b29ba23146101a957806334f96c8c146101cc5780635356dddc146101f75780635e3c6af71461020a57600080fd5b80630aaba53b146101105780630e18b68114610138578063267822471461014257806328c05d031461016d575b600080fd5b61012361011e366004610e63565b610362565b60405190151581526020015b60405180910390f35b61014061055c565b005b600154610155906001600160a01b031681565b6040516001600160a01b03909116815260200161012f565b61019061017b366004610ecb565b60009081526006602052604090205460801b90565b6040516001600160801b0319909116815260200161012f565b6101236101b7366004610ee4565b60036020526000908152604090205460ff1681565b6004546101df906001600160401b031681565b6040516001600160401b03909116815260200161012f565b610140610205366004610ee4565b6105e5565b610212600181565b60405161ffff909116815260200161012f565b610123610233366004610f2c565b6001600160801b031916600090815260056020526040902054151590565b61014061025f366004610ee4565b6106d0565b61026d60025481565b60405190815260200161012f565b61028e610289366004610f2c565b610750565b60405161012f9190600060c082019050825182526001600160401b0360208401511660208301526001600160401b0360408401511660408301526001600160401b03606084015116606083015263ffffffff608084015116608083015260018060a01b0360a08401511660a083015292915050565b610190610311366004610f47565b61083b565b610123610324366004610f70565b610897565b610140610337366004610ee4565b6108cc565b600054610155906001600160a01b031681565b6101df61035d366004610fd7565b6108e1565b600084861061037357506000610552565b856000610381600188611036565b90508860005b8681101561053e57826000036103a4576000945050505050610552565b83600116600114806103b557508284145b15610488576002600160f81b8989848181106103d3576103d361104f565b6040516001600160f81b03199094166020858101919091520291909101356021830152506041810184905260610160408051601f198184030181529082905261041b91611065565b602060405180830381855afa158015610438573d6000803e3d6000fd5b5050506040513d601f19601f8201168201806040525081019061045b9190611094565b91505b6001841615801561046e57508315155b1561048357600193841c939290921c9161045e565b61052e565b6002600160f81b838a8a858181106104a2576104a261104f565b6040516001600160f81b0319909516602086810191909152602186019490945292909202013560418301525060610160408051601f19818403018152908290526104eb91611065565b602060405180830381855afa158015610508573d6000803e3d6000fd5b5050506040513d601f19601f8201168201806040525081019061052b9190611094565b91505b600193841c9392831c9201610387565b508115801561054c57508481145b93505050505b9695505050505050565b6001546001600160a01b0316331461058e57604051631d0022d160e01b81523360048201526024015b60405180910390fd5b60008054336001600160a01b0319808316821784556001805490911690556040516001600160a01b0390921692909183917ff8ccb027dfcd135e000e9d45e6cc2d662578a8825d4c45b5e32e0adf67e79ec691a350565b6105ed610cd0565b6001600160a01b03811660009081526003602052604090205460ff1661063157604051633fec552960e01b81526001600160a01b0382166004820152602401610585565b60025460010361065f57604051632455099d60e11b81526001600160a01b0382166004820152602401610585565b6001600160a01b0381166000908152600360205260408120805460ff191690556002805460019290610692908490611036565b909155505060405133906001600160a01b038316907fa007c1f6d6080b51fd9ab4297dee2b32cdce4888f3c9ad057288fc33dcadb6c090600090a350565b6106d8610cd0565b6001600160a01b0381166106ff5760405163d92e233d60e01b815260040160405180910390fd5b600180546001600160a01b0319166001600160a01b0383811691821790925560008054604051929316917fe5cd1c804f1c9cc6d7009e4c0fb532f0e2d8863524c3323a6b3790c3f80bf25c9190a350565b6040805160c081018252600080825260208201819052918101829052606081018290526080810182905260a0810191909152506001600160801b03198116600090815260056020908152604091829020825160c081018452815480825260018301546001600160401b0380821695840195909552680100000000000000008104851695830195909552600160801b85049093166060820152600160c01b90930463ffffffff166080840152600201546001600160a01b031660a083015261083657604051636a5244ab60e11b81526001600160801b031983166004820152602401610585565b919050565b6004546000906001600160401b039081169083161061087857604051630159abc960e51b81526001600160401b0383166004820152602401610585565b506001600160401b031660009081526007602052604090205460801b90565b6000806108a387610750565b90506108c18686836080015163ffffffff1687878660000151610362565b979650505050505050565b6108d4610cd0565b6108de8133610cff565b50565b60006108eb610de6565b6001600160801b031984166109135760405163fc6c65df60e01b815260040160405180910390fd5b8261093157604051639dd854d360e01b815260040160405180910390fd5b8163ffffffff16600003610958576040516358836d6d60e01b815260040160405180910390fd5b6001600160801b0319841660009081526005602052604090208054156109dc5780548490036109a65760405163e83f2e6960e01b81526001600160801b031986166004820152602401610585565b80546040516370bebdb160e11b81526001600160801b031987166004820152602481019190915260448101859052606401610585565b60008481526006602052604090205460801b6001600160801b0319811615610a2a5760405163de44b82d60e01b8152600481018690526001600160801b031982166024820152604401610585565b6004546001600160401b03169250610a438360016110ad565b600460006101000a8154816001600160401b0302191690836001600160401b0316021790555060004290506040518060c00160405280878152602001856001600160401b03168152602001826001600160401b03168152602001436001600160401b031681526020018663ffffffff168152602001336001600160a01b031681525060056000896001600160801b0319166001600160801b03191681526020019081526020016000206000820151816000015560208201518160010160006101000a8154816001600160401b0302191690836001600160401b0316021790555060408201518160010160086101000a8154816001600160401b0302191690836001600160401b0316021790555060608201518160010160106101000a8154816001600160401b0302191690836001600160401b0316021790555060808201518160010160186101000a81548163ffffffff021916908363ffffffff16021790555060a08201518160020160006101000a8154816001600160a01b0302191690836001600160a01b03160217905550905050866006600088815260200190815260200160002060006101000a8154816001600160801b03021916908360801c02179055508660076000866001600160401b03166001600160401b0316815260200190815260200160002060006101000a8154816001600160801b03021916908360801c0217905550836001600160401b031686886001600160801b0319167f42daf66391ba34ca41475e6cc3f60f21d122854678cc05f85a210de69fdc850c888533604051610cbe9392919063ffffffff9390931683526001600160401b039190911660208301526001600160a01b0316604082015260600190565b60405180910390a45050509392505050565b6000546001600160a01b03163314610cfd57604051630bd4212160e11b8152336004820152602401610585565b565b6001600160a01b038216610d265760405163d92e233d60e01b815260040160405180910390fd5b6001600160a01b03821660009081526003602052604090205460ff1615610d6b576040516325019ddb60e21b81526001600160a01b0383166004820152602401610585565b6001600160a01b0382166000908152600360205260408120805460ff191660019081179091556002805491929091610da49084906110cc565b90915550506040516001600160a01b0380831691908416907fd70794aee7ce40a1d5b28381c62e215884808f1b1af74ca65ec351ceb3cc8f3990600090a35050565b3360009081526003602052604090205460ff16610cfd57604051631765348f60e21b8152336004820152602401610585565b60008083601f840112610e2a57600080fd5b5081356001600160401b03811115610e4157600080fd5b6020830191508360208260051b8501011115610e5c57600080fd5b9250929050565b60008060008060008060a08789031215610e7c57600080fd5b86359550602087013594506040870135935060608701356001600160401b03811115610ea757600080fd5b610eb389828a01610e18565b979a9699509497949695608090950135949350505050565b600060208284031215610edd57600080fd5b5035919050565b600060208284031215610ef657600080fd5b81356001600160a01b0381168114610f0d57600080fd5b9392505050565b80356001600160801b03198116811461083657600080fd5b600060208284031215610f3e57600080fd5b610f0d82610f14565b600060208284031215610f5957600080fd5b81356001600160401b0381168114610f0d57600080fd5b600080600080600060808688031215610f8857600080fd5b610f9186610f14565b9450602086013593506040860135925060608601356001600160401b03811115610fba57600080fd5b610fc688828901610e18565b969995985093965092949392505050565b600080600060608486031215610fec57600080fd5b610ff584610f14565b925060208401359150604084013563ffffffff8116811461101557600080fd5b809150509250925092565b634e487b7160e01b600052601160045260246000fd5b8181038181111561104957611049611020565b92915050565b634e487b7160e01b600052603260045260246000fd5b6000825160005b81811015611086576020818601810151858301520161106c565b506000920191825250919050565b6000602082840312156110a657600080fd5b5051919050565b6001600160401b03818116838216019081111561104957611049611020565b808201808211156110495761104961102056",
}

// AnchorRegistryABI is the input ABI used to generate the binding from.
// Deprecated: Use AnchorRegistryMetaData.ABI instead.
var AnchorRegistryABI = AnchorRegistryMetaData.ABI

// AnchorRegistryBin is the compiled bytecode used for deploying new contracts.
// Deprecated: Use AnchorRegistryMetaData.Bin instead.
var AnchorRegistryBin = AnchorRegistryMetaData.Bin

// DeployAnchorRegistry deploys a new Ethereum contract, binding an instance of AnchorRegistry to it.
func DeployAnchorRegistry(auth *bind.TransactOpts, backend bind.ContractBackend, initialAdmin common.Address, initialWriter common.Address) (common.Address, *types.Transaction, *AnchorRegistry, error) {
	parsed, err := AnchorRegistryMetaData.GetAbi()
	if err != nil {
		return common.Address{}, nil, nil, err
	}
	if parsed == nil {
		return common.Address{}, nil, nil, errors.New("GetABI returned nil")
	}

	address, tx, contract, err := bind.DeployContract(auth, *parsed, common.FromHex(AnchorRegistryBin), backend, initialAdmin, initialWriter)
	if err != nil {
		return common.Address{}, nil, nil, err
	}
	return address, tx, &AnchorRegistry{AnchorRegistryCaller: AnchorRegistryCaller{contract: contract}, AnchorRegistryTransactor: AnchorRegistryTransactor{contract: contract}, AnchorRegistryFilterer: AnchorRegistryFilterer{contract: contract}}, nil
}

// AnchorRegistry is an auto generated Go binding around an Ethereum contract.
type AnchorRegistry struct {
	AnchorRegistryCaller     // Read-only binding to the contract
	AnchorRegistryTransactor // Write-only binding to the contract
	AnchorRegistryFilterer   // Log filterer for contract events
}

// AnchorRegistryCaller is an auto generated read-only Go binding around an Ethereum contract.
type AnchorRegistryCaller struct {
	contract *bind.BoundContract // Generic contract wrapper for the low level calls
}

// AnchorRegistryTransactor is an auto generated write-only Go binding around an Ethereum contract.
type AnchorRegistryTransactor struct {
	contract *bind.BoundContract // Generic contract wrapper for the low level calls
}

// AnchorRegistryFilterer is an auto generated log filtering Go binding around an Ethereum contract events.
type AnchorRegistryFilterer struct {
	contract *bind.BoundContract // Generic contract wrapper for the low level calls
}

// AnchorRegistrySession is an auto generated Go binding around an Ethereum contract,
// with pre-set call and transact options.
type AnchorRegistrySession struct {
	Contract     *AnchorRegistry   // Generic contract binding to set the session for
	CallOpts     bind.CallOpts     // Call options to use throughout this session
	TransactOpts bind.TransactOpts // Transaction auth options to use throughout this session
}

// AnchorRegistryCallerSession is an auto generated read-only Go binding around an Ethereum contract,
// with pre-set call options.
type AnchorRegistryCallerSession struct {
	Contract *AnchorRegistryCaller // Generic contract caller binding to set the session for
	CallOpts bind.CallOpts         // Call options to use throughout this session
}

// AnchorRegistryTransactorSession is an auto generated write-only Go binding around an Ethereum contract,
// with pre-set transact options.
type AnchorRegistryTransactorSession struct {
	Contract     *AnchorRegistryTransactor // Generic contract transactor binding to set the session for
	TransactOpts bind.TransactOpts         // Transaction auth options to use throughout this session
}

// AnchorRegistryRaw is an auto generated low-level Go binding around an Ethereum contract.
type AnchorRegistryRaw struct {
	Contract *AnchorRegistry // Generic contract binding to access the raw methods on
}

// AnchorRegistryCallerRaw is an auto generated low-level read-only Go binding around an Ethereum contract.
type AnchorRegistryCallerRaw struct {
	Contract *AnchorRegistryCaller // Generic read-only contract binding to access the raw methods on
}

// AnchorRegistryTransactorRaw is an auto generated low-level write-only Go binding around an Ethereum contract.
type AnchorRegistryTransactorRaw struct {
	Contract *AnchorRegistryTransactor // Generic write-only contract binding to access the raw methods on
}

// NewAnchorRegistry creates a new instance of AnchorRegistry, bound to a specific deployed contract.
func NewAnchorRegistry(address common.Address, backend bind.ContractBackend) (*AnchorRegistry, error) {
	contract, err := bindAnchorRegistry(address, backend, backend, backend)
	if err != nil {
		return nil, err
	}
	return &AnchorRegistry{AnchorRegistryCaller: AnchorRegistryCaller{contract: contract}, AnchorRegistryTransactor: AnchorRegistryTransactor{contract: contract}, AnchorRegistryFilterer: AnchorRegistryFilterer{contract: contract}}, nil
}

// NewAnchorRegistryCaller creates a new read-only instance of AnchorRegistry, bound to a specific deployed contract.
func NewAnchorRegistryCaller(address common.Address, caller bind.ContractCaller) (*AnchorRegistryCaller, error) {
	contract, err := bindAnchorRegistry(address, caller, nil, nil)
	if err != nil {
		return nil, err
	}
	return &AnchorRegistryCaller{contract: contract}, nil
}

// NewAnchorRegistryTransactor creates a new write-only instance of AnchorRegistry, bound to a specific deployed contract.
func NewAnchorRegistryTransactor(address common.Address, transactor bind.ContractTransactor) (*AnchorRegistryTransactor, error) {
	contract, err := bindAnchorRegistry(address, nil, transactor, nil)
	if err != nil {
		return nil, err
	}
	return &AnchorRegistryTransactor{contract: contract}, nil
}

// NewAnchorRegistryFilterer creates a new log filterer instance of AnchorRegistry, bound to a specific deployed contract.
func NewAnchorRegistryFilterer(address common.Address, filterer bind.ContractFilterer) (*AnchorRegistryFilterer, error) {
	contract, err := bindAnchorRegistry(address, nil, nil, filterer)
	if err != nil {
		return nil, err
	}
	return &AnchorRegistryFilterer{contract: contract}, nil
}

// bindAnchorRegistry binds a generic wrapper to an already deployed contract.
func bindAnchorRegistry(address common.Address, caller bind.ContractCaller, transactor bind.ContractTransactor, filterer bind.ContractFilterer) (*bind.BoundContract, error) {
	parsed, err := AnchorRegistryMetaData.GetAbi()
	if err != nil {
		return nil, err
	}
	return bind.NewBoundContract(address, *parsed, caller, transactor, filterer), nil
}

// Call invokes the (constant) contract method with params as input values and
// sets the output to result. The result type might be a single field for simple
// returns, a slice of interfaces for anonymous returns and a struct for named
// returns.
func (_AnchorRegistry *AnchorRegistryRaw) Call(opts *bind.CallOpts, result *[]interface{}, method string, params ...interface{}) error {
	return _AnchorRegistry.Contract.AnchorRegistryCaller.contract.Call(opts, result, method, params...)
}

// Transfer initiates a plain transaction to move funds to the contract, calling
// its default method if one is available.
func (_AnchorRegistry *AnchorRegistryRaw) Transfer(opts *bind.TransactOpts) (*types.Transaction, error) {
	return _AnchorRegistry.Contract.AnchorRegistryTransactor.contract.Transfer(opts)
}

// Transact invokes the (paid) contract method with params as input values.
func (_AnchorRegistry *AnchorRegistryRaw) Transact(opts *bind.TransactOpts, method string, params ...interface{}) (*types.Transaction, error) {
	return _AnchorRegistry.Contract.AnchorRegistryTransactor.contract.Transact(opts, method, params...)
}

// Call invokes the (constant) contract method with params as input values and
// sets the output to result. The result type might be a single field for simple
// returns, a slice of interfaces for anonymous returns and a struct for named
// returns.
func (_AnchorRegistry *AnchorRegistryCallerRaw) Call(opts *bind.CallOpts, result *[]interface{}, method string, params ...interface{}) error {
	return _AnchorRegistry.Contract.contract.Call(opts, result, method, params...)
}

// Transfer initiates a plain transaction to move funds to the contract, calling
// its default method if one is available.
func (_AnchorRegistry *AnchorRegistryTransactorRaw) Transfer(opts *bind.TransactOpts) (*types.Transaction, error) {
	return _AnchorRegistry.Contract.contract.Transfer(opts)
}

// Transact invokes the (paid) contract method with params as input values.
func (_AnchorRegistry *AnchorRegistryTransactorRaw) Transact(opts *bind.TransactOpts, method string, params ...interface{}) (*types.Transaction, error) {
	return _AnchorRegistry.Contract.contract.Transact(opts, method, params...)
}

// MERKLEFORMATVERSION is a free data retrieval call binding the contract method 0x5e3c6af7.
//
// Solidity: function MERKLE_FORMAT_VERSION() view returns(uint16)
func (_AnchorRegistry *AnchorRegistryCaller) MERKLEFORMATVERSION(opts *bind.CallOpts) (uint16, error) {
	var out []interface{}
	err := _AnchorRegistry.contract.Call(opts, &out, "MERKLE_FORMAT_VERSION")

	if err != nil {
		return *new(uint16), err
	}

	out0 := *abi.ConvertType(out[0], new(uint16)).(*uint16)

	return out0, err

}

// MERKLEFORMATVERSION is a free data retrieval call binding the contract method 0x5e3c6af7.
//
// Solidity: function MERKLE_FORMAT_VERSION() view returns(uint16)
func (_AnchorRegistry *AnchorRegistrySession) MERKLEFORMATVERSION() (uint16, error) {
	return _AnchorRegistry.Contract.MERKLEFORMATVERSION(&_AnchorRegistry.CallOpts)
}

// MERKLEFORMATVERSION is a free data retrieval call binding the contract method 0x5e3c6af7.
//
// Solidity: function MERKLE_FORMAT_VERSION() view returns(uint16)
func (_AnchorRegistry *AnchorRegistryCallerSession) MERKLEFORMATVERSION() (uint16, error) {
	return _AnchorRegistry.Contract.MERKLEFORMATVERSION(&_AnchorRegistry.CallOpts)
}

// Admin is a free data retrieval call binding the contract method 0xf851a440.
//
// Solidity: function admin() view returns(address)
func (_AnchorRegistry *AnchorRegistryCaller) Admin(opts *bind.CallOpts) (common.Address, error) {
	var out []interface{}
	err := _AnchorRegistry.contract.Call(opts, &out, "admin")

	if err != nil {
		return *new(common.Address), err
	}

	out0 := *abi.ConvertType(out[0], new(common.Address)).(*common.Address)

	return out0, err

}

// Admin is a free data retrieval call binding the contract method 0xf851a440.
//
// Solidity: function admin() view returns(address)
func (_AnchorRegistry *AnchorRegistrySession) Admin() (common.Address, error) {
	return _AnchorRegistry.Contract.Admin(&_AnchorRegistry.CallOpts)
}

// Admin is a free data retrieval call binding the contract method 0xf851a440.
//
// Solidity: function admin() view returns(address)
func (_AnchorRegistry *AnchorRegistryCallerSession) Admin() (common.Address, error) {
	return _AnchorRegistry.Contract.Admin(&_AnchorRegistry.CallOpts)
}

// AnchorCount is a free data retrieval call binding the contract method 0x34f96c8c.
//
// Solidity: function anchorCount() view returns(uint64)
func (_AnchorRegistry *AnchorRegistryCaller) AnchorCount(opts *bind.CallOpts) (uint64, error) {
	var out []interface{}
	err := _AnchorRegistry.contract.Call(opts, &out, "anchorCount")

	if err != nil {
		return *new(uint64), err
	}

	out0 := *abi.ConvertType(out[0], new(uint64)).(*uint64)

	return out0, err

}

// AnchorCount is a free data retrieval call binding the contract method 0x34f96c8c.
//
// Solidity: function anchorCount() view returns(uint64)
func (_AnchorRegistry *AnchorRegistrySession) AnchorCount() (uint64, error) {
	return _AnchorRegistry.Contract.AnchorCount(&_AnchorRegistry.CallOpts)
}

// AnchorCount is a free data retrieval call binding the contract method 0x34f96c8c.
//
// Solidity: function anchorCount() view returns(uint64)
func (_AnchorRegistry *AnchorRegistryCallerSession) AnchorCount() (uint64, error) {
	return _AnchorRegistry.Contract.AnchorCount(&_AnchorRegistry.CallOpts)
}

// AnchorGroupIdAt is a free data retrieval call binding the contract method 0xc46d034b.
//
// Solidity: function anchorGroupIdAt(uint64 seq) view returns(bytes16)
func (_AnchorRegistry *AnchorRegistryCaller) AnchorGroupIdAt(opts *bind.CallOpts, seq uint64) ([16]byte, error) {
	var out []interface{}
	err := _AnchorRegistry.contract.Call(opts, &out, "anchorGroupIdAt", seq)

	if err != nil {
		return *new([16]byte), err
	}

	out0 := *abi.ConvertType(out[0], new([16]byte)).(*[16]byte)

	return out0, err

}

// AnchorGroupIdAt is a free data retrieval call binding the contract method 0xc46d034b.
//
// Solidity: function anchorGroupIdAt(uint64 seq) view returns(bytes16)
func (_AnchorRegistry *AnchorRegistrySession) AnchorGroupIdAt(seq uint64) ([16]byte, error) {
	return _AnchorRegistry.Contract.AnchorGroupIdAt(&_AnchorRegistry.CallOpts, seq)
}

// AnchorGroupIdAt is a free data retrieval call binding the contract method 0xc46d034b.
//
// Solidity: function anchorGroupIdAt(uint64 seq) view returns(bytes16)
func (_AnchorRegistry *AnchorRegistryCallerSession) AnchorGroupIdAt(seq uint64) ([16]byte, error) {
	return _AnchorRegistry.Contract.AnchorGroupIdAt(&_AnchorRegistry.CallOpts, seq)
}

// AnchorGroupIdOf is a free data retrieval call binding the contract method 0x28c05d03.
//
// Solidity: function anchorGroupIdOf(bytes32 merkleRoot) view returns(bytes16)
func (_AnchorRegistry *AnchorRegistryCaller) AnchorGroupIdOf(opts *bind.CallOpts, merkleRoot [32]byte) ([16]byte, error) {
	var out []interface{}
	err := _AnchorRegistry.contract.Call(opts, &out, "anchorGroupIdOf", merkleRoot)

	if err != nil {
		return *new([16]byte), err
	}

	out0 := *abi.ConvertType(out[0], new([16]byte)).(*[16]byte)

	return out0, err

}

// AnchorGroupIdOf is a free data retrieval call binding the contract method 0x28c05d03.
//
// Solidity: function anchorGroupIdOf(bytes32 merkleRoot) view returns(bytes16)
func (_AnchorRegistry *AnchorRegistrySession) AnchorGroupIdOf(merkleRoot [32]byte) ([16]byte, error) {
	return _AnchorRegistry.Contract.AnchorGroupIdOf(&_AnchorRegistry.CallOpts, merkleRoot)
}

// AnchorGroupIdOf is a free data retrieval call binding the contract method 0x28c05d03.
//
// Solidity: function anchorGroupIdOf(bytes32 merkleRoot) view returns(bytes16)
func (_AnchorRegistry *AnchorRegistryCallerSession) AnchorGroupIdOf(merkleRoot [32]byte) ([16]byte, error) {
	return _AnchorRegistry.Contract.AnchorGroupIdOf(&_AnchorRegistry.CallOpts, merkleRoot)
}

// GetAnchor is a free data retrieval call binding the contract method 0xaa01e7ee.
//
// Solidity: function getAnchor(bytes16 anchorGroupId) view returns((bytes32,uint64,uint64,uint64,uint32,address) a)
func (_AnchorRegistry *AnchorRegistryCaller) GetAnchor(opts *bind.CallOpts, anchorGroupId [16]byte) (AnchorRegistryAnchor, error) {
	var out []interface{}
	err := _AnchorRegistry.contract.Call(opts, &out, "getAnchor", anchorGroupId)

	if err != nil {
		return *new(AnchorRegistryAnchor), err
	}

	out0 := *abi.ConvertType(out[0], new(AnchorRegistryAnchor)).(*AnchorRegistryAnchor)

	return out0, err

}

// GetAnchor is a free data retrieval call binding the contract method 0xaa01e7ee.
//
// Solidity: function getAnchor(bytes16 anchorGroupId) view returns((bytes32,uint64,uint64,uint64,uint32,address) a)
func (_AnchorRegistry *AnchorRegistrySession) GetAnchor(anchorGroupId [16]byte) (AnchorRegistryAnchor, error) {
	return _AnchorRegistry.Contract.GetAnchor(&_AnchorRegistry.CallOpts, anchorGroupId)
}

// GetAnchor is a free data retrieval call binding the contract method 0xaa01e7ee.
//
// Solidity: function getAnchor(bytes16 anchorGroupId) view returns((bytes32,uint64,uint64,uint64,uint32,address) a)
func (_AnchorRegistry *AnchorRegistryCallerSession) GetAnchor(anchorGroupId [16]byte) (AnchorRegistryAnchor, error) {
	return _AnchorRegistry.Contract.GetAnchor(&_AnchorRegistry.CallOpts, anchorGroupId)
}

// IsAnchored is a free data retrieval call binding the contract method 0x5f6be1d9.
//
// Solidity: function isAnchored(bytes16 anchorGroupId) view returns(bool)
func (_AnchorRegistry *AnchorRegistryCaller) IsAnchored(opts *bind.CallOpts, anchorGroupId [16]byte) (bool, error) {
	var out []interface{}
	err := _AnchorRegistry.contract.Call(opts, &out, "isAnchored", anchorGroupId)

	if err != nil {
		return *new(bool), err
	}

	out0 := *abi.ConvertType(out[0], new(bool)).(*bool)

	return out0, err

}

// IsAnchored is a free data retrieval call binding the contract method 0x5f6be1d9.
//
// Solidity: function isAnchored(bytes16 anchorGroupId) view returns(bool)
func (_AnchorRegistry *AnchorRegistrySession) IsAnchored(anchorGroupId [16]byte) (bool, error) {
	return _AnchorRegistry.Contract.IsAnchored(&_AnchorRegistry.CallOpts, anchorGroupId)
}

// IsAnchored is a free data retrieval call binding the contract method 0x5f6be1d9.
//
// Solidity: function isAnchored(bytes16 anchorGroupId) view returns(bool)
func (_AnchorRegistry *AnchorRegistryCallerSession) IsAnchored(anchorGroupId [16]byte) (bool, error) {
	return _AnchorRegistry.Contract.IsAnchored(&_AnchorRegistry.CallOpts, anchorGroupId)
}

// IsWriter is a free data retrieval call binding the contract method 0x2b29ba23.
//
// Solidity: function isWriter(address ) view returns(bool)
func (_AnchorRegistry *AnchorRegistryCaller) IsWriter(opts *bind.CallOpts, arg0 common.Address) (bool, error) {
	var out []interface{}
	err := _AnchorRegistry.contract.Call(opts, &out, "isWriter", arg0)

	if err != nil {
		return *new(bool), err
	}

	out0 := *abi.ConvertType(out[0], new(bool)).(*bool)

	return out0, err

}

// IsWriter is a free data retrieval call binding the contract method 0x2b29ba23.
//
// Solidity: function isWriter(address ) view returns(bool)
func (_AnchorRegistry *AnchorRegistrySession) IsWriter(arg0 common.Address) (bool, error) {
	return _AnchorRegistry.Contract.IsWriter(&_AnchorRegistry.CallOpts, arg0)
}

// IsWriter is a free data retrieval call binding the contract method 0x2b29ba23.
//
// Solidity: function isWriter(address ) view returns(bool)
func (_AnchorRegistry *AnchorRegistryCallerSession) IsWriter(arg0 common.Address) (bool, error) {
	return _AnchorRegistry.Contract.IsWriter(&_AnchorRegistry.CallOpts, arg0)
}

// PendingAdmin is a free data retrieval call binding the contract method 0x26782247.
//
// Solidity: function pendingAdmin() view returns(address)
func (_AnchorRegistry *AnchorRegistryCaller) PendingAdmin(opts *bind.CallOpts) (common.Address, error) {
	var out []interface{}
	err := _AnchorRegistry.contract.Call(opts, &out, "pendingAdmin")

	if err != nil {
		return *new(common.Address), err
	}

	out0 := *abi.ConvertType(out[0], new(common.Address)).(*common.Address)

	return out0, err

}

// PendingAdmin is a free data retrieval call binding the contract method 0x26782247.
//
// Solidity: function pendingAdmin() view returns(address)
func (_AnchorRegistry *AnchorRegistrySession) PendingAdmin() (common.Address, error) {
	return _AnchorRegistry.Contract.PendingAdmin(&_AnchorRegistry.CallOpts)
}

// PendingAdmin is a free data retrieval call binding the contract method 0x26782247.
//
// Solidity: function pendingAdmin() view returns(address)
func (_AnchorRegistry *AnchorRegistryCallerSession) PendingAdmin() (common.Address, error) {
	return _AnchorRegistry.Contract.PendingAdmin(&_AnchorRegistry.CallOpts)
}

// VerifyInclusion is a free data retrieval call binding the contract method 0xcceb3008.
//
// Solidity: function verifyInclusion(bytes16 anchorGroupId, bytes32 leaf, uint256 leafIndex, bytes32[] proof) view returns(bool)
func (_AnchorRegistry *AnchorRegistryCaller) VerifyInclusion(opts *bind.CallOpts, anchorGroupId [16]byte, leaf [32]byte, leafIndex *big.Int, proof [][32]byte) (bool, error) {
	var out []interface{}
	err := _AnchorRegistry.contract.Call(opts, &out, "verifyInclusion", anchorGroupId, leaf, leafIndex, proof)

	if err != nil {
		return *new(bool), err
	}

	out0 := *abi.ConvertType(out[0], new(bool)).(*bool)

	return out0, err

}

// VerifyInclusion is a free data retrieval call binding the contract method 0xcceb3008.
//
// Solidity: function verifyInclusion(bytes16 anchorGroupId, bytes32 leaf, uint256 leafIndex, bytes32[] proof) view returns(bool)
func (_AnchorRegistry *AnchorRegistrySession) VerifyInclusion(anchorGroupId [16]byte, leaf [32]byte, leafIndex *big.Int, proof [][32]byte) (bool, error) {
	return _AnchorRegistry.Contract.VerifyInclusion(&_AnchorRegistry.CallOpts, anchorGroupId, leaf, leafIndex, proof)
}

// VerifyInclusion is a free data retrieval call binding the contract method 0xcceb3008.
//
// Solidity: function verifyInclusion(bytes16 anchorGroupId, bytes32 leaf, uint256 leafIndex, bytes32[] proof) view returns(bool)
func (_AnchorRegistry *AnchorRegistryCallerSession) VerifyInclusion(anchorGroupId [16]byte, leaf [32]byte, leafIndex *big.Int, proof [][32]byte) (bool, error) {
	return _AnchorRegistry.Contract.VerifyInclusion(&_AnchorRegistry.CallOpts, anchorGroupId, leaf, leafIndex, proof)
}

// VerifyProof is a free data retrieval call binding the contract method 0x0aaba53b.
//
// Solidity: function verifyProof(bytes32 leaf, uint256 leafIndex, uint256 treeSize, bytes32[] proof, bytes32 root) pure returns(bool)
func (_AnchorRegistry *AnchorRegistryCaller) VerifyProof(opts *bind.CallOpts, leaf [32]byte, leafIndex *big.Int, treeSize *big.Int, proof [][32]byte, root [32]byte) (bool, error) {
	var out []interface{}
	err := _AnchorRegistry.contract.Call(opts, &out, "verifyProof", leaf, leafIndex, treeSize, proof, root)

	if err != nil {
		return *new(bool), err
	}

	out0 := *abi.ConvertType(out[0], new(bool)).(*bool)

	return out0, err

}

// VerifyProof is a free data retrieval call binding the contract method 0x0aaba53b.
//
// Solidity: function verifyProof(bytes32 leaf, uint256 leafIndex, uint256 treeSize, bytes32[] proof, bytes32 root) pure returns(bool)
func (_AnchorRegistry *AnchorRegistrySession) VerifyProof(leaf [32]byte, leafIndex *big.Int, treeSize *big.Int, proof [][32]byte, root [32]byte) (bool, error) {
	return _AnchorRegistry.Contract.VerifyProof(&_AnchorRegistry.CallOpts, leaf, leafIndex, treeSize, proof, root)
}

// VerifyProof is a free data retrieval call binding the contract method 0x0aaba53b.
//
// Solidity: function verifyProof(bytes32 leaf, uint256 leafIndex, uint256 treeSize, bytes32[] proof, bytes32 root) pure returns(bool)
func (_AnchorRegistry *AnchorRegistryCallerSession) VerifyProof(leaf [32]byte, leafIndex *big.Int, treeSize *big.Int, proof [][32]byte, root [32]byte) (bool, error) {
	return _AnchorRegistry.Contract.VerifyProof(&_AnchorRegistry.CallOpts, leaf, leafIndex, treeSize, proof, root)
}

// WriterCount is a free data retrieval call binding the contract method 0xa1b01c36.
//
// Solidity: function writerCount() view returns(uint256)
func (_AnchorRegistry *AnchorRegistryCaller) WriterCount(opts *bind.CallOpts) (*big.Int, error) {
	var out []interface{}
	err := _AnchorRegistry.contract.Call(opts, &out, "writerCount")

	if err != nil {
		return *new(*big.Int), err
	}

	out0 := *abi.ConvertType(out[0], new(*big.Int)).(**big.Int)

	return out0, err

}

// WriterCount is a free data retrieval call binding the contract method 0xa1b01c36.
//
// Solidity: function writerCount() view returns(uint256)
func (_AnchorRegistry *AnchorRegistrySession) WriterCount() (*big.Int, error) {
	return _AnchorRegistry.Contract.WriterCount(&_AnchorRegistry.CallOpts)
}

// WriterCount is a free data retrieval call binding the contract method 0xa1b01c36.
//
// Solidity: function writerCount() view returns(uint256)
func (_AnchorRegistry *AnchorRegistryCallerSession) WriterCount() (*big.Int, error) {
	return _AnchorRegistry.Contract.WriterCount(&_AnchorRegistry.CallOpts)
}

// AcceptAdmin is a paid mutator transaction binding the contract method 0x0e18b681.
//
// Solidity: function acceptAdmin() returns()
func (_AnchorRegistry *AnchorRegistryTransactor) AcceptAdmin(opts *bind.TransactOpts) (*types.Transaction, error) {
	return _AnchorRegistry.contract.Transact(opts, "acceptAdmin")
}

// AcceptAdmin is a paid mutator transaction binding the contract method 0x0e18b681.
//
// Solidity: function acceptAdmin() returns()
func (_AnchorRegistry *AnchorRegistrySession) AcceptAdmin() (*types.Transaction, error) {
	return _AnchorRegistry.Contract.AcceptAdmin(&_AnchorRegistry.TransactOpts)
}

// AcceptAdmin is a paid mutator transaction binding the contract method 0x0e18b681.
//
// Solidity: function acceptAdmin() returns()
func (_AnchorRegistry *AnchorRegistryTransactorSession) AcceptAdmin() (*types.Transaction, error) {
	return _AnchorRegistry.Contract.AcceptAdmin(&_AnchorRegistry.TransactOpts)
}

// AddWriter is a paid mutator transaction binding the contract method 0xda2824a8.
//
// Solidity: function addWriter(address writer) returns()
func (_AnchorRegistry *AnchorRegistryTransactor) AddWriter(opts *bind.TransactOpts, writer common.Address) (*types.Transaction, error) {
	return _AnchorRegistry.contract.Transact(opts, "addWriter", writer)
}

// AddWriter is a paid mutator transaction binding the contract method 0xda2824a8.
//
// Solidity: function addWriter(address writer) returns()
func (_AnchorRegistry *AnchorRegistrySession) AddWriter(writer common.Address) (*types.Transaction, error) {
	return _AnchorRegistry.Contract.AddWriter(&_AnchorRegistry.TransactOpts, writer)
}

// AddWriter is a paid mutator transaction binding the contract method 0xda2824a8.
//
// Solidity: function addWriter(address writer) returns()
func (_AnchorRegistry *AnchorRegistryTransactorSession) AddWriter(writer common.Address) (*types.Transaction, error) {
	return _AnchorRegistry.Contract.AddWriter(&_AnchorRegistry.TransactOpts, writer)
}

// Anchor is a paid mutator transaction binding the contract method 0xfc286c33.
//
// Solidity: function anchor(bytes16 anchorGroupId, bytes32 merkleRoot, uint32 eventCount) returns(uint64 seq)
func (_AnchorRegistry *AnchorRegistryTransactor) Anchor(opts *bind.TransactOpts, anchorGroupId [16]byte, merkleRoot [32]byte, eventCount uint32) (*types.Transaction, error) {
	return _AnchorRegistry.contract.Transact(opts, "anchor", anchorGroupId, merkleRoot, eventCount)
}

// Anchor is a paid mutator transaction binding the contract method 0xfc286c33.
//
// Solidity: function anchor(bytes16 anchorGroupId, bytes32 merkleRoot, uint32 eventCount) returns(uint64 seq)
func (_AnchorRegistry *AnchorRegistrySession) Anchor(anchorGroupId [16]byte, merkleRoot [32]byte, eventCount uint32) (*types.Transaction, error) {
	return _AnchorRegistry.Contract.Anchor(&_AnchorRegistry.TransactOpts, anchorGroupId, merkleRoot, eventCount)
}

// Anchor is a paid mutator transaction binding the contract method 0xfc286c33.
//
// Solidity: function anchor(bytes16 anchorGroupId, bytes32 merkleRoot, uint32 eventCount) returns(uint64 seq)
func (_AnchorRegistry *AnchorRegistryTransactorSession) Anchor(anchorGroupId [16]byte, merkleRoot [32]byte, eventCount uint32) (*types.Transaction, error) {
	return _AnchorRegistry.Contract.Anchor(&_AnchorRegistry.TransactOpts, anchorGroupId, merkleRoot, eventCount)
}

// RemoveWriter is a paid mutator transaction binding the contract method 0x5356dddc.
//
// Solidity: function removeWriter(address writer) returns()
func (_AnchorRegistry *AnchorRegistryTransactor) RemoveWriter(opts *bind.TransactOpts, writer common.Address) (*types.Transaction, error) {
	return _AnchorRegistry.contract.Transact(opts, "removeWriter", writer)
}

// RemoveWriter is a paid mutator transaction binding the contract method 0x5356dddc.
//
// Solidity: function removeWriter(address writer) returns()
func (_AnchorRegistry *AnchorRegistrySession) RemoveWriter(writer common.Address) (*types.Transaction, error) {
	return _AnchorRegistry.Contract.RemoveWriter(&_AnchorRegistry.TransactOpts, writer)
}

// RemoveWriter is a paid mutator transaction binding the contract method 0x5356dddc.
//
// Solidity: function removeWriter(address writer) returns()
func (_AnchorRegistry *AnchorRegistryTransactorSession) RemoveWriter(writer common.Address) (*types.Transaction, error) {
	return _AnchorRegistry.Contract.RemoveWriter(&_AnchorRegistry.TransactOpts, writer)
}

// TransferAdmin is a paid mutator transaction binding the contract method 0x75829def.
//
// Solidity: function transferAdmin(address newAdmin) returns()
func (_AnchorRegistry *AnchorRegistryTransactor) TransferAdmin(opts *bind.TransactOpts, newAdmin common.Address) (*types.Transaction, error) {
	return _AnchorRegistry.contract.Transact(opts, "transferAdmin", newAdmin)
}

// TransferAdmin is a paid mutator transaction binding the contract method 0x75829def.
//
// Solidity: function transferAdmin(address newAdmin) returns()
func (_AnchorRegistry *AnchorRegistrySession) TransferAdmin(newAdmin common.Address) (*types.Transaction, error) {
	return _AnchorRegistry.Contract.TransferAdmin(&_AnchorRegistry.TransactOpts, newAdmin)
}

// TransferAdmin is a paid mutator transaction binding the contract method 0x75829def.
//
// Solidity: function transferAdmin(address newAdmin) returns()
func (_AnchorRegistry *AnchorRegistryTransactorSession) TransferAdmin(newAdmin common.Address) (*types.Transaction, error) {
	return _AnchorRegistry.Contract.TransferAdmin(&_AnchorRegistry.TransactOpts, newAdmin)
}

// AnchorRegistryAdminTransferStartedIterator is returned from FilterAdminTransferStarted and is used to iterate over the raw logs and unpacked data for AdminTransferStarted events raised by the AnchorRegistry contract.
type AnchorRegistryAdminTransferStartedIterator struct {
	Event *AnchorRegistryAdminTransferStarted // Event containing the contract specifics and raw log

	contract *bind.BoundContract // Generic contract to use for unpacking event data
	event    string              // Event name to use for unpacking event data

	logs chan types.Log        // Log channel receiving the found contract events
	sub  ethereum.Subscription // Subscription for errors, completion and termination
	done bool                  // Whether the subscription completed delivering logs
	fail error                 // Occurred error to stop iteration
}

// Next advances the iterator to the subsequent event, returning whether there
// are any more events found. In case of a retrieval or parsing error, false is
// returned and Error() can be queried for the exact failure.
func (it *AnchorRegistryAdminTransferStartedIterator) Next() bool {
	// If the iterator failed, stop iterating
	if it.fail != nil {
		return false
	}
	// If the iterator completed, deliver directly whatever's available
	if it.done {
		select {
		case log := <-it.logs:
			it.Event = new(AnchorRegistryAdminTransferStarted)
			if err := it.contract.UnpackLog(it.Event, it.event, log); err != nil {
				it.fail = err
				return false
			}
			it.Event.Raw = log
			return true

		default:
			return false
		}
	}
	// Iterator still in progress, wait for either a data or an error event
	select {
	case log := <-it.logs:
		it.Event = new(AnchorRegistryAdminTransferStarted)
		if err := it.contract.UnpackLog(it.Event, it.event, log); err != nil {
			it.fail = err
			return false
		}
		it.Event.Raw = log
		return true

	case err := <-it.sub.Err():
		it.done = true
		it.fail = err
		return it.Next()
	}
}

// Error returns any retrieval or parsing error occurred during filtering.
func (it *AnchorRegistryAdminTransferStartedIterator) Error() error {
	return it.fail
}

// Close terminates the iteration process, releasing any pending underlying
// resources.
func (it *AnchorRegistryAdminTransferStartedIterator) Close() error {
	it.sub.Unsubscribe()
	return nil
}

// AnchorRegistryAdminTransferStarted represents a AdminTransferStarted event raised by the AnchorRegistry contract.
type AnchorRegistryAdminTransferStarted struct {
	CurrentAdmin common.Address
	PendingAdmin common.Address
	Raw          types.Log // Blockchain specific contextual infos
}

// FilterAdminTransferStarted is a free log retrieval operation binding the contract event 0xe5cd1c804f1c9cc6d7009e4c0fb532f0e2d8863524c3323a6b3790c3f80bf25c.
//
// Solidity: event AdminTransferStarted(address indexed currentAdmin, address indexed pendingAdmin)
func (_AnchorRegistry *AnchorRegistryFilterer) FilterAdminTransferStarted(opts *bind.FilterOpts, currentAdmin []common.Address, pendingAdmin []common.Address) (*AnchorRegistryAdminTransferStartedIterator, error) {

	var currentAdminRule []interface{}
	for _, currentAdminItem := range currentAdmin {
		currentAdminRule = append(currentAdminRule, currentAdminItem)
	}
	var pendingAdminRule []interface{}
	for _, pendingAdminItem := range pendingAdmin {
		pendingAdminRule = append(pendingAdminRule, pendingAdminItem)
	}

	logs, sub, err := _AnchorRegistry.contract.FilterLogs(opts, "AdminTransferStarted", currentAdminRule, pendingAdminRule)
	if err != nil {
		return nil, err
	}
	return &AnchorRegistryAdminTransferStartedIterator{contract: _AnchorRegistry.contract, event: "AdminTransferStarted", logs: logs, sub: sub}, nil
}

// WatchAdminTransferStarted is a free log subscription operation binding the contract event 0xe5cd1c804f1c9cc6d7009e4c0fb532f0e2d8863524c3323a6b3790c3f80bf25c.
//
// Solidity: event AdminTransferStarted(address indexed currentAdmin, address indexed pendingAdmin)
func (_AnchorRegistry *AnchorRegistryFilterer) WatchAdminTransferStarted(opts *bind.WatchOpts, sink chan<- *AnchorRegistryAdminTransferStarted, currentAdmin []common.Address, pendingAdmin []common.Address) (event.Subscription, error) {

	var currentAdminRule []interface{}
	for _, currentAdminItem := range currentAdmin {
		currentAdminRule = append(currentAdminRule, currentAdminItem)
	}
	var pendingAdminRule []interface{}
	for _, pendingAdminItem := range pendingAdmin {
		pendingAdminRule = append(pendingAdminRule, pendingAdminItem)
	}

	logs, sub, err := _AnchorRegistry.contract.WatchLogs(opts, "AdminTransferStarted", currentAdminRule, pendingAdminRule)
	if err != nil {
		return nil, err
	}
	return event.NewSubscription(func(quit <-chan struct{}) error {
		defer sub.Unsubscribe()
		for {
			select {
			case log := <-logs:
				// New log arrived, parse the event and forward to the user
				event := new(AnchorRegistryAdminTransferStarted)
				if err := _AnchorRegistry.contract.UnpackLog(event, "AdminTransferStarted", log); err != nil {
					// If the signature doesn't match, skip this log.
					if errors.Is(err, bind.ErrEventSignatureMismatch) {
						continue
					}
					return err
				}
				event.Raw = log

				select {
				case sink <- event:
				case err := <-sub.Err():
					return err
				case <-quit:
					return nil
				}
			case err := <-sub.Err():
				return err
			case <-quit:
				return nil
			}
		}
	}), nil
}

// ParseAdminTransferStarted is a log parse operation binding the contract event 0xe5cd1c804f1c9cc6d7009e4c0fb532f0e2d8863524c3323a6b3790c3f80bf25c.
//
// Solidity: event AdminTransferStarted(address indexed currentAdmin, address indexed pendingAdmin)
func (_AnchorRegistry *AnchorRegistryFilterer) ParseAdminTransferStarted(log types.Log) (*AnchorRegistryAdminTransferStarted, error) {
	event := new(AnchorRegistryAdminTransferStarted)
	if err := _AnchorRegistry.contract.UnpackLog(event, "AdminTransferStarted", log); err != nil {
		return nil, err
	}
	event.Raw = log
	return event, nil
}

// AnchorRegistryAdminTransferredIterator is returned from FilterAdminTransferred and is used to iterate over the raw logs and unpacked data for AdminTransferred events raised by the AnchorRegistry contract.
type AnchorRegistryAdminTransferredIterator struct {
	Event *AnchorRegistryAdminTransferred // Event containing the contract specifics and raw log

	contract *bind.BoundContract // Generic contract to use for unpacking event data
	event    string              // Event name to use for unpacking event data

	logs chan types.Log        // Log channel receiving the found contract events
	sub  ethereum.Subscription // Subscription for errors, completion and termination
	done bool                  // Whether the subscription completed delivering logs
	fail error                 // Occurred error to stop iteration
}

// Next advances the iterator to the subsequent event, returning whether there
// are any more events found. In case of a retrieval or parsing error, false is
// returned and Error() can be queried for the exact failure.
func (it *AnchorRegistryAdminTransferredIterator) Next() bool {
	// If the iterator failed, stop iterating
	if it.fail != nil {
		return false
	}
	// If the iterator completed, deliver directly whatever's available
	if it.done {
		select {
		case log := <-it.logs:
			it.Event = new(AnchorRegistryAdminTransferred)
			if err := it.contract.UnpackLog(it.Event, it.event, log); err != nil {
				it.fail = err
				return false
			}
			it.Event.Raw = log
			return true

		default:
			return false
		}
	}
	// Iterator still in progress, wait for either a data or an error event
	select {
	case log := <-it.logs:
		it.Event = new(AnchorRegistryAdminTransferred)
		if err := it.contract.UnpackLog(it.Event, it.event, log); err != nil {
			it.fail = err
			return false
		}
		it.Event.Raw = log
		return true

	case err := <-it.sub.Err():
		it.done = true
		it.fail = err
		return it.Next()
	}
}

// Error returns any retrieval or parsing error occurred during filtering.
func (it *AnchorRegistryAdminTransferredIterator) Error() error {
	return it.fail
}

// Close terminates the iteration process, releasing any pending underlying
// resources.
func (it *AnchorRegistryAdminTransferredIterator) Close() error {
	it.sub.Unsubscribe()
	return nil
}

// AnchorRegistryAdminTransferred represents a AdminTransferred event raised by the AnchorRegistry contract.
type AnchorRegistryAdminTransferred struct {
	PreviousAdmin common.Address
	NewAdmin      common.Address
	Raw           types.Log // Blockchain specific contextual infos
}

// FilterAdminTransferred is a free log retrieval operation binding the contract event 0xf8ccb027dfcd135e000e9d45e6cc2d662578a8825d4c45b5e32e0adf67e79ec6.
//
// Solidity: event AdminTransferred(address indexed previousAdmin, address indexed newAdmin)
func (_AnchorRegistry *AnchorRegistryFilterer) FilterAdminTransferred(opts *bind.FilterOpts, previousAdmin []common.Address, newAdmin []common.Address) (*AnchorRegistryAdminTransferredIterator, error) {

	var previousAdminRule []interface{}
	for _, previousAdminItem := range previousAdmin {
		previousAdminRule = append(previousAdminRule, previousAdminItem)
	}
	var newAdminRule []interface{}
	for _, newAdminItem := range newAdmin {
		newAdminRule = append(newAdminRule, newAdminItem)
	}

	logs, sub, err := _AnchorRegistry.contract.FilterLogs(opts, "AdminTransferred", previousAdminRule, newAdminRule)
	if err != nil {
		return nil, err
	}
	return &AnchorRegistryAdminTransferredIterator{contract: _AnchorRegistry.contract, event: "AdminTransferred", logs: logs, sub: sub}, nil
}

// WatchAdminTransferred is a free log subscription operation binding the contract event 0xf8ccb027dfcd135e000e9d45e6cc2d662578a8825d4c45b5e32e0adf67e79ec6.
//
// Solidity: event AdminTransferred(address indexed previousAdmin, address indexed newAdmin)
func (_AnchorRegistry *AnchorRegistryFilterer) WatchAdminTransferred(opts *bind.WatchOpts, sink chan<- *AnchorRegistryAdminTransferred, previousAdmin []common.Address, newAdmin []common.Address) (event.Subscription, error) {

	var previousAdminRule []interface{}
	for _, previousAdminItem := range previousAdmin {
		previousAdminRule = append(previousAdminRule, previousAdminItem)
	}
	var newAdminRule []interface{}
	for _, newAdminItem := range newAdmin {
		newAdminRule = append(newAdminRule, newAdminItem)
	}

	logs, sub, err := _AnchorRegistry.contract.WatchLogs(opts, "AdminTransferred", previousAdminRule, newAdminRule)
	if err != nil {
		return nil, err
	}
	return event.NewSubscription(func(quit <-chan struct{}) error {
		defer sub.Unsubscribe()
		for {
			select {
			case log := <-logs:
				// New log arrived, parse the event and forward to the user
				event := new(AnchorRegistryAdminTransferred)
				if err := _AnchorRegistry.contract.UnpackLog(event, "AdminTransferred", log); err != nil {
					// If the signature doesn't match, skip this log.
					if errors.Is(err, bind.ErrEventSignatureMismatch) {
						continue
					}
					return err
				}
				event.Raw = log

				select {
				case sink <- event:
				case err := <-sub.Err():
					return err
				case <-quit:
					return nil
				}
			case err := <-sub.Err():
				return err
			case <-quit:
				return nil
			}
		}
	}), nil
}

// ParseAdminTransferred is a log parse operation binding the contract event 0xf8ccb027dfcd135e000e9d45e6cc2d662578a8825d4c45b5e32e0adf67e79ec6.
//
// Solidity: event AdminTransferred(address indexed previousAdmin, address indexed newAdmin)
func (_AnchorRegistry *AnchorRegistryFilterer) ParseAdminTransferred(log types.Log) (*AnchorRegistryAdminTransferred, error) {
	event := new(AnchorRegistryAdminTransferred)
	if err := _AnchorRegistry.contract.UnpackLog(event, "AdminTransferred", log); err != nil {
		return nil, err
	}
	event.Raw = log
	return event, nil
}

// AnchorRegistryAnchorRecordedIterator is returned from FilterAnchorRecorded and is used to iterate over the raw logs and unpacked data for AnchorRecorded events raised by the AnchorRegistry contract.
type AnchorRegistryAnchorRecordedIterator struct {
	Event *AnchorRegistryAnchorRecorded // Event containing the contract specifics and raw log

	contract *bind.BoundContract // Generic contract to use for unpacking event data
	event    string              // Event name to use for unpacking event data

	logs chan types.Log        // Log channel receiving the found contract events
	sub  ethereum.Subscription // Subscription for errors, completion and termination
	done bool                  // Whether the subscription completed delivering logs
	fail error                 // Occurred error to stop iteration
}

// Next advances the iterator to the subsequent event, returning whether there
// are any more events found. In case of a retrieval or parsing error, false is
// returned and Error() can be queried for the exact failure.
func (it *AnchorRegistryAnchorRecordedIterator) Next() bool {
	// If the iterator failed, stop iterating
	if it.fail != nil {
		return false
	}
	// If the iterator completed, deliver directly whatever's available
	if it.done {
		select {
		case log := <-it.logs:
			it.Event = new(AnchorRegistryAnchorRecorded)
			if err := it.contract.UnpackLog(it.Event, it.event, log); err != nil {
				it.fail = err
				return false
			}
			it.Event.Raw = log
			return true

		default:
			return false
		}
	}
	// Iterator still in progress, wait for either a data or an error event
	select {
	case log := <-it.logs:
		it.Event = new(AnchorRegistryAnchorRecorded)
		if err := it.contract.UnpackLog(it.Event, it.event, log); err != nil {
			it.fail = err
			return false
		}
		it.Event.Raw = log
		return true

	case err := <-it.sub.Err():
		it.done = true
		it.fail = err
		return it.Next()
	}
}

// Error returns any retrieval or parsing error occurred during filtering.
func (it *AnchorRegistryAnchorRecordedIterator) Error() error {
	return it.fail
}

// Close terminates the iteration process, releasing any pending underlying
// resources.
func (it *AnchorRegistryAnchorRecordedIterator) Close() error {
	it.sub.Unsubscribe()
	return nil
}

// AnchorRegistryAnchorRecorded represents a AnchorRecorded event raised by the AnchorRegistry contract.
type AnchorRegistryAnchorRecorded struct {
	AnchorGroupId [16]byte
	MerkleRoot    [32]byte
	Seq           uint64
	EventCount    uint32
	AnchoredAt    uint64
	Submitter     common.Address
	Raw           types.Log // Blockchain specific contextual infos
}

// FilterAnchorRecorded is a free log retrieval operation binding the contract event 0x42daf66391ba34ca41475e6cc3f60f21d122854678cc05f85a210de69fdc850c.
//
// Solidity: event AnchorRecorded(bytes16 indexed anchorGroupId, bytes32 indexed merkleRoot, uint64 indexed seq, uint32 eventCount, uint64 anchoredAt, address submitter)
func (_AnchorRegistry *AnchorRegistryFilterer) FilterAnchorRecorded(opts *bind.FilterOpts, anchorGroupId [][16]byte, merkleRoot [][32]byte, seq []uint64) (*AnchorRegistryAnchorRecordedIterator, error) {

	var anchorGroupIdRule []interface{}
	for _, anchorGroupIdItem := range anchorGroupId {
		anchorGroupIdRule = append(anchorGroupIdRule, anchorGroupIdItem)
	}
	var merkleRootRule []interface{}
	for _, merkleRootItem := range merkleRoot {
		merkleRootRule = append(merkleRootRule, merkleRootItem)
	}
	var seqRule []interface{}
	for _, seqItem := range seq {
		seqRule = append(seqRule, seqItem)
	}

	logs, sub, err := _AnchorRegistry.contract.FilterLogs(opts, "AnchorRecorded", anchorGroupIdRule, merkleRootRule, seqRule)
	if err != nil {
		return nil, err
	}
	return &AnchorRegistryAnchorRecordedIterator{contract: _AnchorRegistry.contract, event: "AnchorRecorded", logs: logs, sub: sub}, nil
}

// WatchAnchorRecorded is a free log subscription operation binding the contract event 0x42daf66391ba34ca41475e6cc3f60f21d122854678cc05f85a210de69fdc850c.
//
// Solidity: event AnchorRecorded(bytes16 indexed anchorGroupId, bytes32 indexed merkleRoot, uint64 indexed seq, uint32 eventCount, uint64 anchoredAt, address submitter)
func (_AnchorRegistry *AnchorRegistryFilterer) WatchAnchorRecorded(opts *bind.WatchOpts, sink chan<- *AnchorRegistryAnchorRecorded, anchorGroupId [][16]byte, merkleRoot [][32]byte, seq []uint64) (event.Subscription, error) {

	var anchorGroupIdRule []interface{}
	for _, anchorGroupIdItem := range anchorGroupId {
		anchorGroupIdRule = append(anchorGroupIdRule, anchorGroupIdItem)
	}
	var merkleRootRule []interface{}
	for _, merkleRootItem := range merkleRoot {
		merkleRootRule = append(merkleRootRule, merkleRootItem)
	}
	var seqRule []interface{}
	for _, seqItem := range seq {
		seqRule = append(seqRule, seqItem)
	}

	logs, sub, err := _AnchorRegistry.contract.WatchLogs(opts, "AnchorRecorded", anchorGroupIdRule, merkleRootRule, seqRule)
	if err != nil {
		return nil, err
	}
	return event.NewSubscription(func(quit <-chan struct{}) error {
		defer sub.Unsubscribe()
		for {
			select {
			case log := <-logs:
				// New log arrived, parse the event and forward to the user
				event := new(AnchorRegistryAnchorRecorded)
				if err := _AnchorRegistry.contract.UnpackLog(event, "AnchorRecorded", log); err != nil {
					// If the signature doesn't match, skip this log.
					if errors.Is(err, bind.ErrEventSignatureMismatch) {
						continue
					}
					return err
				}
				event.Raw = log

				select {
				case sink <- event:
				case err := <-sub.Err():
					return err
				case <-quit:
					return nil
				}
			case err := <-sub.Err():
				return err
			case <-quit:
				return nil
			}
		}
	}), nil
}

// ParseAnchorRecorded is a log parse operation binding the contract event 0x42daf66391ba34ca41475e6cc3f60f21d122854678cc05f85a210de69fdc850c.
//
// Solidity: event AnchorRecorded(bytes16 indexed anchorGroupId, bytes32 indexed merkleRoot, uint64 indexed seq, uint32 eventCount, uint64 anchoredAt, address submitter)
func (_AnchorRegistry *AnchorRegistryFilterer) ParseAnchorRecorded(log types.Log) (*AnchorRegistryAnchorRecorded, error) {
	event := new(AnchorRegistryAnchorRecorded)
	if err := _AnchorRegistry.contract.UnpackLog(event, "AnchorRecorded", log); err != nil {
		return nil, err
	}
	event.Raw = log
	return event, nil
}

// AnchorRegistryWriterAddedIterator is returned from FilterWriterAdded and is used to iterate over the raw logs and unpacked data for WriterAdded events raised by the AnchorRegistry contract.
type AnchorRegistryWriterAddedIterator struct {
	Event *AnchorRegistryWriterAdded // Event containing the contract specifics and raw log

	contract *bind.BoundContract // Generic contract to use for unpacking event data
	event    string              // Event name to use for unpacking event data

	logs chan types.Log        // Log channel receiving the found contract events
	sub  ethereum.Subscription // Subscription for errors, completion and termination
	done bool                  // Whether the subscription completed delivering logs
	fail error                 // Occurred error to stop iteration
}

// Next advances the iterator to the subsequent event, returning whether there
// are any more events found. In case of a retrieval or parsing error, false is
// returned and Error() can be queried for the exact failure.
func (it *AnchorRegistryWriterAddedIterator) Next() bool {
	// If the iterator failed, stop iterating
	if it.fail != nil {
		return false
	}
	// If the iterator completed, deliver directly whatever's available
	if it.done {
		select {
		case log := <-it.logs:
			it.Event = new(AnchorRegistryWriterAdded)
			if err := it.contract.UnpackLog(it.Event, it.event, log); err != nil {
				it.fail = err
				return false
			}
			it.Event.Raw = log
			return true

		default:
			return false
		}
	}
	// Iterator still in progress, wait for either a data or an error event
	select {
	case log := <-it.logs:
		it.Event = new(AnchorRegistryWriterAdded)
		if err := it.contract.UnpackLog(it.Event, it.event, log); err != nil {
			it.fail = err
			return false
		}
		it.Event.Raw = log
		return true

	case err := <-it.sub.Err():
		it.done = true
		it.fail = err
		return it.Next()
	}
}

// Error returns any retrieval or parsing error occurred during filtering.
func (it *AnchorRegistryWriterAddedIterator) Error() error {
	return it.fail
}

// Close terminates the iteration process, releasing any pending underlying
// resources.
func (it *AnchorRegistryWriterAddedIterator) Close() error {
	it.sub.Unsubscribe()
	return nil
}

// AnchorRegistryWriterAdded represents a WriterAdded event raised by the AnchorRegistry contract.
type AnchorRegistryWriterAdded struct {
	Writer common.Address
	By     common.Address
	Raw    types.Log // Blockchain specific contextual infos
}

// FilterWriterAdded is a free log retrieval operation binding the contract event 0xd70794aee7ce40a1d5b28381c62e215884808f1b1af74ca65ec351ceb3cc8f39.
//
// Solidity: event WriterAdded(address indexed writer, address indexed by)
func (_AnchorRegistry *AnchorRegistryFilterer) FilterWriterAdded(opts *bind.FilterOpts, writer []common.Address, by []common.Address) (*AnchorRegistryWriterAddedIterator, error) {

	var writerRule []interface{}
	for _, writerItem := range writer {
		writerRule = append(writerRule, writerItem)
	}
	var byRule []interface{}
	for _, byItem := range by {
		byRule = append(byRule, byItem)
	}

	logs, sub, err := _AnchorRegistry.contract.FilterLogs(opts, "WriterAdded", writerRule, byRule)
	if err != nil {
		return nil, err
	}
	return &AnchorRegistryWriterAddedIterator{contract: _AnchorRegistry.contract, event: "WriterAdded", logs: logs, sub: sub}, nil
}

// WatchWriterAdded is a free log subscription operation binding the contract event 0xd70794aee7ce40a1d5b28381c62e215884808f1b1af74ca65ec351ceb3cc8f39.
//
// Solidity: event WriterAdded(address indexed writer, address indexed by)
func (_AnchorRegistry *AnchorRegistryFilterer) WatchWriterAdded(opts *bind.WatchOpts, sink chan<- *AnchorRegistryWriterAdded, writer []common.Address, by []common.Address) (event.Subscription, error) {

	var writerRule []interface{}
	for _, writerItem := range writer {
		writerRule = append(writerRule, writerItem)
	}
	var byRule []interface{}
	for _, byItem := range by {
		byRule = append(byRule, byItem)
	}

	logs, sub, err := _AnchorRegistry.contract.WatchLogs(opts, "WriterAdded", writerRule, byRule)
	if err != nil {
		return nil, err
	}
	return event.NewSubscription(func(quit <-chan struct{}) error {
		defer sub.Unsubscribe()
		for {
			select {
			case log := <-logs:
				// New log arrived, parse the event and forward to the user
				event := new(AnchorRegistryWriterAdded)
				if err := _AnchorRegistry.contract.UnpackLog(event, "WriterAdded", log); err != nil {
					// If the signature doesn't match, skip this log.
					if errors.Is(err, bind.ErrEventSignatureMismatch) {
						continue
					}
					return err
				}
				event.Raw = log

				select {
				case sink <- event:
				case err := <-sub.Err():
					return err
				case <-quit:
					return nil
				}
			case err := <-sub.Err():
				return err
			case <-quit:
				return nil
			}
		}
	}), nil
}

// ParseWriterAdded is a log parse operation binding the contract event 0xd70794aee7ce40a1d5b28381c62e215884808f1b1af74ca65ec351ceb3cc8f39.
//
// Solidity: event WriterAdded(address indexed writer, address indexed by)
func (_AnchorRegistry *AnchorRegistryFilterer) ParseWriterAdded(log types.Log) (*AnchorRegistryWriterAdded, error) {
	event := new(AnchorRegistryWriterAdded)
	if err := _AnchorRegistry.contract.UnpackLog(event, "WriterAdded", log); err != nil {
		return nil, err
	}
	event.Raw = log
	return event, nil
}

// AnchorRegistryWriterRemovedIterator is returned from FilterWriterRemoved and is used to iterate over the raw logs and unpacked data for WriterRemoved events raised by the AnchorRegistry contract.
type AnchorRegistryWriterRemovedIterator struct {
	Event *AnchorRegistryWriterRemoved // Event containing the contract specifics and raw log

	contract *bind.BoundContract // Generic contract to use for unpacking event data
	event    string              // Event name to use for unpacking event data

	logs chan types.Log        // Log channel receiving the found contract events
	sub  ethereum.Subscription // Subscription for errors, completion and termination
	done bool                  // Whether the subscription completed delivering logs
	fail error                 // Occurred error to stop iteration
}

// Next advances the iterator to the subsequent event, returning whether there
// are any more events found. In case of a retrieval or parsing error, false is
// returned and Error() can be queried for the exact failure.
func (it *AnchorRegistryWriterRemovedIterator) Next() bool {
	// If the iterator failed, stop iterating
	if it.fail != nil {
		return false
	}
	// If the iterator completed, deliver directly whatever's available
	if it.done {
		select {
		case log := <-it.logs:
			it.Event = new(AnchorRegistryWriterRemoved)
			if err := it.contract.UnpackLog(it.Event, it.event, log); err != nil {
				it.fail = err
				return false
			}
			it.Event.Raw = log
			return true

		default:
			return false
		}
	}
	// Iterator still in progress, wait for either a data or an error event
	select {
	case log := <-it.logs:
		it.Event = new(AnchorRegistryWriterRemoved)
		if err := it.contract.UnpackLog(it.Event, it.event, log); err != nil {
			it.fail = err
			return false
		}
		it.Event.Raw = log
		return true

	case err := <-it.sub.Err():
		it.done = true
		it.fail = err
		return it.Next()
	}
}

// Error returns any retrieval or parsing error occurred during filtering.
func (it *AnchorRegistryWriterRemovedIterator) Error() error {
	return it.fail
}

// Close terminates the iteration process, releasing any pending underlying
// resources.
func (it *AnchorRegistryWriterRemovedIterator) Close() error {
	it.sub.Unsubscribe()
	return nil
}

// AnchorRegistryWriterRemoved represents a WriterRemoved event raised by the AnchorRegistry contract.
type AnchorRegistryWriterRemoved struct {
	Writer common.Address
	By     common.Address
	Raw    types.Log // Blockchain specific contextual infos
}

// FilterWriterRemoved is a free log retrieval operation binding the contract event 0xa007c1f6d6080b51fd9ab4297dee2b32cdce4888f3c9ad057288fc33dcadb6c0.
//
// Solidity: event WriterRemoved(address indexed writer, address indexed by)
func (_AnchorRegistry *AnchorRegistryFilterer) FilterWriterRemoved(opts *bind.FilterOpts, writer []common.Address, by []common.Address) (*AnchorRegistryWriterRemovedIterator, error) {

	var writerRule []interface{}
	for _, writerItem := range writer {
		writerRule = append(writerRule, writerItem)
	}
	var byRule []interface{}
	for _, byItem := range by {
		byRule = append(byRule, byItem)
	}

	logs, sub, err := _AnchorRegistry.contract.FilterLogs(opts, "WriterRemoved", writerRule, byRule)
	if err != nil {
		return nil, err
	}
	return &AnchorRegistryWriterRemovedIterator{contract: _AnchorRegistry.contract, event: "WriterRemoved", logs: logs, sub: sub}, nil
}

// WatchWriterRemoved is a free log subscription operation binding the contract event 0xa007c1f6d6080b51fd9ab4297dee2b32cdce4888f3c9ad057288fc33dcadb6c0.
//
// Solidity: event WriterRemoved(address indexed writer, address indexed by)
func (_AnchorRegistry *AnchorRegistryFilterer) WatchWriterRemoved(opts *bind.WatchOpts, sink chan<- *AnchorRegistryWriterRemoved, writer []common.Address, by []common.Address) (event.Subscription, error) {

	var writerRule []interface{}
	for _, writerItem := range writer {
		writerRule = append(writerRule, writerItem)
	}
	var byRule []interface{}
	for _, byItem := range by {
		byRule = append(byRule, byItem)
	}

	logs, sub, err := _AnchorRegistry.contract.WatchLogs(opts, "WriterRemoved", writerRule, byRule)
	if err != nil {
		return nil, err
	}
	return event.NewSubscription(func(quit <-chan struct{}) error {
		defer sub.Unsubscribe()
		for {
			select {
			case log := <-logs:
				// New log arrived, parse the event and forward to the user
				event := new(AnchorRegistryWriterRemoved)
				if err := _AnchorRegistry.contract.UnpackLog(event, "WriterRemoved", log); err != nil {
					// If the signature doesn't match, skip this log.
					if errors.Is(err, bind.ErrEventSignatureMismatch) {
						continue
					}
					return err
				}
				event.Raw = log

				select {
				case sink <- event:
				case err := <-sub.Err():
					return err
				case <-quit:
					return nil
				}
			case err := <-sub.Err():
				return err
			case <-quit:
				return nil
			}
		}
	}), nil
}

// ParseWriterRemoved is a log parse operation binding the contract event 0xa007c1f6d6080b51fd9ab4297dee2b32cdce4888f3c9ad057288fc33dcadb6c0.
//
// Solidity: event WriterRemoved(address indexed writer, address indexed by)
func (_AnchorRegistry *AnchorRegistryFilterer) ParseWriterRemoved(log types.Log) (*AnchorRegistryWriterRemoved, error) {
	event := new(AnchorRegistryWriterRemoved)
	if err := _AnchorRegistry.contract.UnpackLog(event, "WriterRemoved", log); err != nil {
		return nil, err
	}
	event.Raw = log
	return event, nil
}
